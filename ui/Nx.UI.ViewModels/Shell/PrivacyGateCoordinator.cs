// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Shell;

/// <summary>Holds a session out of the workspace until the privacy notice gate lets it through, then attaches it; also discards the held session on sign-out and releases it on disposal.</summary>
internal sealed class PrivacyGateCoordinator
{
    private static readonly TimeSpan s_connectWait = TimeSpan.FromSeconds(15);

    private readonly PrivacyNoticeGateViewModel _gate;
    private readonly TimeProvider _time;
    private readonly IPrivacyNoticeClientSource? _clients;
    private readonly Func<IWorkspaceSession, Task> _attach;
    private readonly Func<Task> _signOutActive;
    private readonly Action<bool> _setShowingChooseServer;
    private readonly Func<bool> _hasActiveWorkspace;
    private IWorkspaceSession? _pendingGateSession;

    /// <summary>Initializes a new <see cref="PrivacyGateCoordinator"/> and subscribes to the gate.</summary>
    public PrivacyGateCoordinator(
        PrivacyNoticeGateViewModel gate,
        TimeProvider time,
        IPrivacyNoticeClientSource? clients,
        Func<IWorkspaceSession, Task> attach,
        Func<Task> signOutActive,
        Action<bool> setShowingChooseServer,
        Func<bool> hasActiveWorkspace)
    {
        _gate = gate;
        _time = time;
        _clients = clients;
        _attach = attach;
        _signOutActive = signOutActive;
        _setShowingChooseServer = setShowingChooseServer;
        _hasActiveWorkspace = hasActiveWorkspace;

        _gate.Cleared += this.OnPrivacyNoticeCleared;
        _gate.SignOutRequested = () => _ = this.SignOutFromPrivacyGateAsync();
    }

    /// <summary>Creates the gate view model; without a store and a client source the gate is disabled and always lets the workspace through.</summary>
    public static PrivacyNoticeGateViewModel CreateGate(
        LocalizationService loc, IPrivacyAckStore? ackStore, IPrivacyNoticeClientSource? clients, TimeProvider time, int noticeVersion)
        => new(loc, ackStore ?? NullPrivacyAckStore.Instance, clients ?? NullPrivacyNoticeClientSource.Instance, time, noticeVersion);

    /// <summary>Evaluates the gate for a freshly signed-in session and attaches it, or holds it back. Takes over the session.</summary>
    public async Task OnSignedInAsync(IWorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        bool mayShow;
        try
        {
            mayShow = await _gate.EvaluateAsync(session.Account.ScopeKey, mayBlockOnTransportFailure: true).ConfigureAwait(true);
            if (!mayShow)
            {
                await this.DiscardPendingGateSessionAsync().ConfigureAwait(true);
            }
        }
        catch (Exception)
        {
            await this.ReleaseAsync(session).ConfigureAwait(true);
            throw;
        }

        if (mayShow)
        {
            await _attach(session).ConfigureAwait(true);
        }
        else
        {
            _pendingGateSession = session;
        }
    }

    /// <summary>Restores a session: attaches it when the notice is acknowledged locally, otherwise holds it out of the workspace until the server confirms the acknowledgement. Takes over the session.</summary>
    public async Task AttachOrHoldRestoredAsync(IWorkspaceSession session, CancellationToken ct)
    {
        string restoredScope = session.Account.ScopeKey;
        bool mayShow;
        try
        {
            mayShow = !_gate.HasClient(restoredScope)
                || await _gate.IsLocallyAcknowledgedAsync(restoredScope, ct).ConfigureAwait(true);
        }
        catch (Exception)
        {
            await this.ReleaseAsync(session).ConfigureAwait(true);
            throw;
        }

        if (mayShow)
        {
            await _attach(session).ConfigureAwait(true);
        }
        else
        {
            // Not covered locally: hold the session out of the workspace until the server confirms the acknowledgement.
            _pendingGateSession = session;
            _ = this.EvaluatePendingRestoreAsync(session);
        }
    }

    /// <summary>Releases a session that was never attached.</summary>
    public async Task ReleaseAsync(IWorkspaceSession session)
    {
        await session.DisposeAsync().ConfigureAwait(true);
        _clients?.Release(session);
    }

    /// <summary>Re-checks the notice for a scope after its connection came back; never throws.</summary>
    public async Task RecheckAsync(string scopeKey)
    {
        try
        {
            _ = await _gate.RecheckAsync(scopeKey).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A background re-check never surfaces an exception to the UI thread.
        }
    }

    /// <summary>Disposes the session held back by the gate, if any.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_pendingGateSession is { } held)
        {
            _pendingGateSession = null;
            await this.ReleaseAsync(held).ConfigureAwait(true);
        }
    }

    private async Task EvaluatePendingRestoreAsync(IWorkspaceSession session)
    {
        try
        {
            if (session is ISessionConnectionWorkspaceSession connection
                && connection.ConnectionState != WorkspaceConnectionState.Connected)
            {
                TaskCompletionSource connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnState(WorkspaceConnectionState state)
                {
                    if (state is WorkspaceConnectionState.Connected or WorkspaceConnectionState.SignedOut)
                    {
                        _ = connected.TrySetResult();
                    }
                }

                connection.ConnectionStateChanged += OnState;
                try
                {
                    if (connection.ConnectionState == WorkspaceConnectionState.Connected)
                    {
                        _ = connected.TrySetResult();
                    }

                    _gate.ShowChecking();
                    try
                    {
                        await connected.Task.WaitAsync(s_connectWait, _time).ConfigureAwait(true);
                    }
                    catch (TimeoutException)
                    {
                        // Evaluate anyway: a failed check shows the retry screen.
                    }
                }
                finally
                {
                    connection.ConnectionStateChanged -= OnState;
                }
            }

            if (!ReferenceEquals(_pendingGateSession, session))
            {
                return;
            }

            if (await _gate.EvaluateAsync(session.Account.ScopeKey, mayBlockOnTransportFailure: true).ConfigureAwait(true))
            {
                this.OnPrivacyNoticeCleared(session.Account.ScopeKey);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed evaluation leaves the gate in its last blocking state; the member can retry or sign out.
        }
    }

    private void OnPrivacyNoticeCleared(string scopeKey)
    {
        IWorkspaceSession? pending = _pendingGateSession;
        if (pending is null || !string.Equals(pending.Account.ScopeKey, scopeKey, StringComparison.Ordinal))
        {
            return;
        }

        _pendingGateSession = null;
        _ = this.AttachPendingAsync(pending);
    }

    private async Task AttachPendingAsync(IWorkspaceSession session)
    {
        try
        {
            await _attach(session).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The attach owns the session and has disposed it; the choose-server screen stays.
        }
    }

    private async Task SignOutFromPrivacyGateAsync()
    {
        try
        {
            if (_pendingGateSession is not null)
            {
                await this.DiscardPendingGateSessionAsync().ConfigureAwait(true);
                _setShowingChooseServer(true);
            }
            else if (_hasActiveWorkspace())
            {
                await _signOutActive().ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sign-out never surfaces an exception to the UI thread.
        }
        finally
        {
            _gate.Reset();
        }
    }

    /// <summary>Signs out and disposes a session held back by the gate; deletes no local data, scope key or acknowledgement.</summary>
    private async Task DiscardPendingGateSessionAsync()
    {
        IWorkspaceSession? pending = _pendingGateSession;
        _pendingGateSession = null;
        if (pending is null)
        {
            return;
        }

        if (pending is ISessionConnectionWorkspaceSession connection)
        {
            await connection.SignOutAsync().ConfigureAwait(true);
        }

        await this.ReleaseAsync(pending).ConfigureAwait(true);
    }

    private sealed class NullPrivacyAckStore : IPrivacyAckStore
    {
        public static NullPrivacyAckStore Instance { get; } = new();

        public Task<PrivacyAckRecord?> GetAsync(string scopeKey, CancellationToken ct = default) => Task.FromResult<PrivacyAckRecord?>(null);

        public Task SaveAsync(string scopeKey, PrivacyAckRecord record, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NullPrivacyNoticeClientSource : IPrivacyNoticeClientSource
    {
        public static NullPrivacyNoticeClientSource Instance { get; } = new();

        public IPrivacyNoticeClient? Find(string scopeKey) => null;

        public void Release(IWorkspaceSession session)
        {
        }
    }
}
