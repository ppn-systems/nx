// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Sessions;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Session;

/// <summary>The store of an account with what keeps its key readable while it is open.</summary>
/// <param name="Store">The store.</param>
/// <param name="KeyLease">Holds the server's value in memory until it is disposed.</param>
public sealed record OpenedLocalData(ILocalWorkspaceStore Store, IDisposable? KeyLease);

/// <summary>The store is opened after the server gave its half of the key, never before.</summary>
public sealed partial class SocketWorkspaceSession : ILocalDataWorkspaceSession
{
    private readonly Func<byte[], CancellationToken, Task<OpenedLocalData>>? _openLocalData;
    private readonly CancellationTokenSource _closing = new();
    private readonly SemaphoreSlim _opening = new(1, 1);
    private volatile TaskCompletionSource _localDataPulse = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _isLocalDataOpen;
    private IDisposable? _keyLease;

    /// <inheritdoc />
    public bool IsLocalDataOpen => _openLocalData is null || _isLocalDataOpen;

    /// <inheritdoc />
    public bool HasAuthenticatedConnection => _lifecycle?.HasAuthenticatedConnection ?? true;

    /// <inheritdoc />
    public async Task<bool> OpenLocalDataAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (this.IsLocalDataOpen)
        {
            return true;
        }

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _closing.Token);
        await _opening.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            return this.IsLocalDataOpen || await this.OpenAfterTheServerAsync(linked.Token).ConfigureAwait(false);
        }
        finally
        {
            _ = _opening.Release();
        }
    }

    private async Task<bool> OpenAfterTheServerAsync(CancellationToken ct)
    {
        SessionLifecycle lifecycle = _lifecycle ?? throw new InvalidOperationException("A closed store needs a session that signs in.");
        for (int attempt = 0; ;)
        {
            // Taken before the look: a change right after it still wakes this.
            Task changed = _localDataPulse.Task;
            if (!lifecycle.HasAuthenticatedConnection || lifecycle.MustChangePassword || _isPasswordChangeRequired)
            {
                // The pause is only a safety net: a connection that came and a changed password both pulse.
                try
                {
                    await changed.WaitAsync(ReconnectBackoff.MonitorInterval, _time, ct).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    // Looked again below.
                }

                continue;
            }

            KeyShareReply reply = await lifecycle.RequestKeyShareAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                switch (reply.Status)
                {
                    case KeyShareStatus.Received:
                        await this.OpenStoreAsync(reply.Value, ct).ConfigureAwait(false);
                        return true;
                    case KeyShareStatus.Refused:
                        return false;
                    case KeyShareStatus.TryAgain:
                    default:
                        try
                        {
                            await changed.WaitAsync(ReconnectBackoff.DelayFor(attempt++, Random.Shared.NextDouble()), _time, ct).ConfigureAwait(false);
                        }
                        catch (TimeoutException)
                        {
                            // The pause is over.
                        }

                        break;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(reply.Value);
            }
        }
    }

    private async Task OpenStoreAsync(byte[] share, CancellationToken ct)
    {
        OpenedLocalData opened = await _openLocalData!(share, ct).ConfigureAwait(false);
        _keyLease = opened.KeyLease;
        _store.Open(opened.Store);
        _isLocalDataOpen = true;

        // A purge that ran before found nothing to remove.
        if (_store.IsWithheld)
        {
            this.StartPurge();
        }
    }

    private void PulseLocalData()
    {
        TaskCompletionSource pulse = _localDataPulse;
        _localDataPulse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = pulse.TrySetResult();
    }

    // Waits for an open under way, so that the store it opens is closed here too.
    private async Task StopOpeningLocalDataAsync()
    {
        await _closing.CancelAsync().ConfigureAwait(false);
        await _opening.WaitAsync().ConfigureAwait(false);
        _ = _opening.Release();
        _store.GiveUp();
    }

    private void ReleaseKeyShare()
    {
        _keyLease?.Dispose();
        _keyLease = null;
        _closing.Dispose();
        _opening.Dispose();
    }
}
