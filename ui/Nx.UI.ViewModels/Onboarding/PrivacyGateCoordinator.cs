// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Shell.Scopes;

namespace Nx.UI.ViewModels.Onboarding;

/// <summary>Holds a session out of the workspace until the privacy notice gate lets it through, then attaches it.</summary>
/// <remarks>
/// At most one session is held. It enters through <see cref="HoldAsync"/> and leaves through <see cref="Take"/>, and whoever
/// takes it attaches, discards or releases it, so each session leaves exactly once.
/// </remarks>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "A CancellationTokenSource without a timer or a wait handle holds nothing to release.")]
internal sealed partial class PrivacyGateCoordinator
{
    private static readonly TimeSpan s_connectWait = TimeSpan.FromSeconds(15);

    private readonly PrivacyNoticeGateViewModel _gate;
    private readonly TimeProvider _time;
    private readonly IPrivacyNoticeClientSource? _clients;
    private readonly Func<IWorkspaceSession, Task> _attach;
    private readonly Func<Task> _signOutActive;
    private readonly Action<bool> _setShowingChooseServer;
    private readonly Func<bool> _hasActiveWorkspace;
    private readonly Action<string?> _declined;
    private readonly Action _declineShown;
    private readonly Func<IWorkspaceSession, Task> _defer;
    private readonly Action<IWorkspaceSession> _released;
    private IWorkspaceSession? _held;

    // Cancelled when the held session leaves the hold, so that an evaluation still running for it shows nothing.
    private CancellationTokenSource? _heldEvaluation;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="PrivacyGateCoordinator"/> and subscribes to the gate.</summary>
    public PrivacyGateCoordinator(
        PrivacyNoticeGateViewModel gate,
        TimeProvider time,
        IPrivacyNoticeClientSource? clients,
        Func<IWorkspaceSession, Task> attach,
        Func<Task> signOutActive,
        Action<bool> setShowingChooseServer,
        Func<bool> hasActiveWorkspace,
        Action<string?> declined,
        Action declineShown,
        Func<IWorkspaceSession, Task> defer,
        Action<IWorkspaceSession> released,
        RequiredPasswordViewModel password,
        IUIDispatcher dispatcher,
        Action<ServerAccountDescriptor> sessionEnded)
    {
        _gate = gate;
        _time = time;
        _clients = clients;
        _attach = attach;
        _signOutActive = signOutActive;
        _setShowingChooseServer = setShowingChooseServer;
        _hasActiveWorkspace = hasActiveWorkspace;
        _declined = declined;
        _declineShown = declineShown;
        _defer = defer;
        _released = released;
        _password = password;
        _dispatcher = dispatcher;
        _sessionEnded = sessionEnded;

        _password.SignOutRequested = () => _ = this.SignOutFromPasswordScreenAsync();
        _gate.Cleared += this.OnPrivacyNoticeCleared;
        _gate.SignOutRequested = () => _ = this.SignOutFromPrivacyGateAsync();
    }

    /// <summary>Whether a session waits for its notice or for a new password.</summary>
    public bool IsHolding => _held is not null;

    /// <summary>Whether a restored session would be held: for a new password, or for a notice not acknowledged on this device.</summary>
    public async Task<bool> NeedsGateAsync(IWorkspaceSession session, CancellationToken ct)
    {
        string scopeKey = session.Account.ScopeKey;
        return session.IsPasswordChangeRequired
            || (_gate.HasClient(scopeKey) && !await _gate.IsLocallyAcknowledgedAsync(scopeKey, ct).ConfigureAwait(true));
    }

    /// <summary>
    /// Gives the held session back, neither signed out nor released, when <paramref name="matches"/> it; the caller owns it
    /// again.
    /// </summary>
    public IWorkspaceSession? SetAside(Func<IWorkspaceSession, bool> matches)
    {
        if (_held is null || !matches(_held))
        {
            return null;
        }

        _gate.Dismiss(_held.Account.ScopeKey);
        return this.Take();
    }

    /// <summary>Creates the gate view model; without a store and a client source the gate is disabled and always lets the workspace through.</summary>
    public static PrivacyNoticeGateViewModel CreateGate(
        LocalizationService loc, IPrivacyAckStore? ackStore, IPrivacyNoticeClientSource? clients, TimeProvider time, int noticeVersion)
        => new(loc, ackStore ?? NullPrivacyAckStore.Instance, clients ?? NullPrivacyNoticeClientSource.Instance, time, noticeVersion);

    /// <summary>Evaluates the gate for a freshly signed-in session and attaches it, or holds it back. Takes over the session.</summary>
    public async Task OnSignedInAsync(IWorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        // A new sign-in supersedes the held session. It goes first: the notice of the new one waits while the gate shows another.
        this.DiscardHeld();

        // The temporary password comes first: the server answers nothing else, the notice neither.
        if (session.IsPasswordChangeRequired)
        {
            await this.HoldForPasswordAsync(session, isRestored: false).ConfigureAwait(true);
            return;
        }

        bool mayShow;
        try
        {
            mayShow = await _gate.EvaluateAsync(session.Account.ScopeKey, mayBlockOnTransportFailure: true).ConfigureAwait(true);
        }
        catch (Exception)
        {
            await this.ReleaseAsync(session).ConfigureAwait(true);
            throw;
        }

        if (mayShow)
        {
            this.DiscardHeldOf(session.Account.ScopeKey);
            await _attach(session).ConfigureAwait(true);
        }
        else
        {
            await this.HoldAsync(session).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Restores a session: attaches it when the notice is acknowledged locally, otherwise holds it out of the workspace until
    /// the server confirms the acknowledgement. Takes over the session. A restored one never replaces a held one: it is handed
    /// back to wait for the hold.
    /// </summary>
    /// <param name="session">The restored session.</param>
    /// <param name="ct">Cancels the look-up of the acknowledgement.</param>
    /// <param name="isSuperseded">Asked after that look-up; when true, the session is released instead.</param>
    public async Task AttachOrHoldRestoredAsync(IWorkspaceSession session, CancellationToken ct, Func<bool>? isSuperseded = null)
    {
        // A temporary password comes first: a notice acknowledged on this device does not skip it.
        if (session.IsPasswordChangeRequired)
        {
            if (isSuperseded?.Invoke() == true)
            {
                await this.ReleaseAsync(session).ConfigureAwait(true);
            }
            else if (_held is not null)
            {
                await _defer(session).ConfigureAwait(true);
            }
            else
            {
                await this.HoldForPasswordAsync(session, isRestored: true).ConfigureAwait(true);
            }

            return;
        }

        string restoredScope = session.Account.ScopeKey;
        bool mayShow;
        try
        {
            mayShow = !await this.NeedsGateAsync(session, ct).ConfigureAwait(true);
        }
        catch (Exception)
        {
            await this.ReleaseAsync(session).ConfigureAwait(true);
            throw;
        }

        if (isSuperseded?.Invoke() == true)
        {
            await this.ReleaseAsync(session).ConfigureAwait(true);
        }
        else if (mayShow)
        {
            await _attach(session).ConfigureAwait(true);
        }
        else if (_held is not null)
        {
            // Asked after the look-up: something came to be held while it ran.
            await _defer(session).ConfigureAwait(true);
        }
        else
        {
            // Not covered locally: hold the session out of the workspace until the server confirms the acknowledgement.
            await this.HoldAsync(session).ConfigureAwait(true);
            if (ReferenceEquals(_held, session))
            {
                _heldEvaluation = new CancellationTokenSource();
                _ = this.EvaluatePendingRestoreAsync(session, _heldEvaluation.Token);
            }
        }
    }

    /// <summary>Releases a session that was never attached.</summary>
    public async Task ReleaseAsync(IWorkspaceSession session)
    {
        await session.DisposeAsync().ConfigureAwait(true);
        _clients?.Release(session);
        _released(session);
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

    /// <summary>Releases the held session, if any, and every session given to the hold from now on.</summary>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        if (this.Take() is { } held)
        {
            await this.ReleaseAsync(held).ConfigureAwait(true);
        }
    }

    // Puts a session into the hold. The one it replaces is discarded without being waited for: its sign-out may take long,
    // and the newer session has its notice to show. After disposal nothing is held.
    private async Task HoldAsync(IWorkspaceSession session)
    {
        if (_disposed)
        {
            await this.ReleaseAsync(session).ConfigureAwait(true);
            return;
        }

        IWorkspaceSession? replaced = this.Take();
        _held = session;
        if (replaced is not null)
        {
            // The gate of the same account is the newer session's to show.
            if (!string.Equals(replaced.Account.ScopeKey, session.Account.ScopeKey, StringComparison.Ordinal))
            {
                _gate.Dismiss(replaced.Account.ScopeKey);
            }

            _ = this.DiscardAsync(replaced);
        }
    }

    // A held session of an account that now attaches directly would stay held for good: it is discarded like a replaced one.
    private void DiscardHeldOf(string scopeKey)
    {
        if (_held is not null && string.Equals(_held.Account.ScopeKey, scopeKey, StringComparison.Ordinal))
        {
            this.DiscardHeld();
        }
    }

    private void DiscardHeld()
    {
        if (this.Take() is { } held)
        {
            _gate.Dismiss(held.Account.ScopeKey);
            _ = this.DiscardAsync(held);
        }
    }

    private IWorkspaceSession? Take()
    {
        IWorkspaceSession? held = _held;
        _held = null;
        this.LeavePasswordScreen();
        _heldEvaluation?.Cancel();
        _heldEvaluation?.Dispose();
        _heldEvaluation = null;
        return held;
    }

    private async Task EvaluatePendingRestoreAsync(IWorkspaceSession session, CancellationToken replaced)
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

                    _gate.ShowChecking(session.Account.ScopeKey);
                    try
                    {
                        await connected.Task.WaitAsync(s_connectWait, _time, replaced).ConfigureAwait(true);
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

            if (!ReferenceEquals(_held, session))
            {
                return;
            }

            if (await _gate.EvaluateAsync(session.Account.ScopeKey, mayBlockOnTransportFailure: true, replaced).ConfigureAwait(true))
            {
                this.OnPrivacyNoticeCleared(session.Account.ScopeKey);
            }
        }
        catch (OperationCanceledException) when (replaced.IsCancellationRequested)
        {
            // The session left the hold.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed evaluation leaves the gate in its last blocking state; the member can retry or sign out.
        }
    }

    private void OnPrivacyNoticeCleared(string scopeKey)
    {
        // A notice cleared for an account of the same scope says nothing about the held password.
        if (_held is null || _leavePasswordScreen is not null || !string.Equals(_held.Account.ScopeKey, scopeKey, StringComparison.Ordinal))
        {
            return;
        }

        _ = this.AttachPendingAsync(this.Take()!);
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
            _declined(_held?.Account.ScopeKey);
            if (this.Take() is { } held)
            {
                // The screen changes before the sign-out is waited for: a sign-in made meanwhile keeps its own notice.
                Task discarded = this.DiscardAsync(held, unregisterPush: true);
                _setShowingChooseServer(true);
                _gate.Dismiss(held.Account.ScopeKey);
                _gate.Reset();
                _declineShown();
                await discarded.ConfigureAwait(true);
                return;
            }

            try
            {
                if (_hasActiveWorkspace())
                {
                    await _signOutActive().ConfigureAwait(true);
                }
            }
            finally
            {
                _gate.Reset();
                _declineShown();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sign-out never surfaces an exception to the UI thread.
        }
    }

    /// <summary>Signs out and disposes a session taken from the hold; deletes no local data, scope key or acknowledgement.</summary>
    private async Task DiscardAsync(IWorkspaceSession session, bool unregisterPush = false)
    {
        // Only the member's own sign-out stops pushes: a replaced session shares its device registration with the newer one.
        if (unregisterPush && session is IPushRegistrationWorkspaceSession push)
        {
            // The stored token goes before the push step, which may wait long for the network.
            if (session is ISessionConnectionWorkspaceSession stored)
            {
                await BoundedSignOut.TryAsync(stored.ForgetTokenAsync, _time).ConfigureAwait(true);
            }

            await BoundedSignOut.TryAsync(push.UnregisterPushAsync, _time).ConfigureAwait(true);
        }

        if (session is ISessionConnectionWorkspaceSession connection)
        {
            await BoundedSignOut.TryAsync(connection.SignOutAsync, _time).ConfigureAwait(true);
        }

        await this.ReleaseAsync(session).ConfigureAwait(true);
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
