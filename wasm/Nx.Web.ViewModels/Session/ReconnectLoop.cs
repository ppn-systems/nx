// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Web.ViewModels.Session;

/// <summary>Keeps the connection alive: monitors it and restores the session with backoff after it drops.</summary>
internal sealed class ReconnectLoop : IDisposable
{
    private static readonly TimeSpan[] s_backoff = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];
    private static readonly TimeSpan s_steadyBackoff = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_monitorInterval = TimeSpan.FromSeconds(3);

    private readonly TimeProvider _time;
    private readonly CancellationToken _lifetime;
    private readonly Func<AdminState> _state;
    private readonly Func<bool> _isConnected;
    private readonly Func<bool> _isOffline;
    private readonly Action<bool> _setOffline;
    private readonly Func<CancellationToken, Task<RestoreOutcome>> _attemptRestore;
    private readonly Action _signOutLocally;
    private Task? _loop;
    private CancellationTokenSource? _loopCts;

    /// <summary>Initializes the loop; every state change goes through the supplied delegates.</summary>
    internal ReconnectLoop(
        TimeProvider time,
        CancellationToken lifetime,
        Func<AdminState> state,
        Func<bool> isConnected,
        Func<bool> isOffline,
        Action<bool> setOffline,
        Func<CancellationToken, Task<RestoreOutcome>> attemptRestore,
        Action signOutLocally)
    {
        _time = time;
        _lifetime = lifetime;
        _state = state;
        _isConnected = isConnected;
        _isOffline = isOffline;
        _setOffline = setOffline;
        _attemptRestore = attemptRestore;
        _signOutLocally = signOutLocally;
    }

    /// <summary>Gets the running loop task, or null when it never started.</summary>
    internal Task? Running => _loop;

    /// <summary>Starts the loop unless it already runs.</summary>
    internal void EnsureLoop(bool initialDelay)
    {
        // A stopped loop may still be unwinding: it does not count as running.
        if (_loop is { IsCompleted: false } && _loopCts is { IsCancellationRequested: false })
        {
            return;
        }

        this.Dispose();
        CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
        _loopCts = cts;
        CancellationToken token = cts.Token;
        _loop = this.RunTrackedAsync(() => this.ConnectionLoopAsync(initialDelay, token));
    }

    /// <summary>Ends the loop at once, also while it waits for a reply.</summary>
    internal void Stop() => _loopCts?.Cancel();

    /// <inheritdoc />
    public void Dispose()
    {
        this.Stop();
        _loopCts?.Dispose();
        _loopCts = null;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background loop must never surface an unobserved exception; failures only end the loop.")]
    internal async Task RunTrackedAsync(Func<Task> work)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception)
        {
            // Nothing sensitive is logged; the next trigger (visibility, sign-in) restarts the loop.
        }
    }

    private static TimeSpan BackoffFor(int attempt)
        => attempt < s_backoff.Length ? s_backoff[attempt] : s_steadyBackoff;

    private async Task ConnectionLoopAsync(bool initialDelay, CancellationToken ct)
    {
        int attempt = 0;
        bool delayFirst = initialDelay;
        while (!ct.IsCancellationRequested
            && _state() is AdminState.Starting or AdminState.SignedIn or AdminState.MustChangePassword)
        {
            if (delayFirst)
            {
                delayFirst = false;
                await Task.Delay(BackoffFor(attempt++), _time, ct).ConfigureAwait(false);
                continue;
            }

            if (_isConnected())
            {
                attempt = 0;
                await Task.Delay(s_monitorInterval, _time, ct).ConfigureAwait(false);
                continue;
            }

            if (_state() == AdminState.MustChangePassword)
            {
                return;
            }

            if (!_isOffline())
            {
                _setOffline(true);
            }

            RestoreOutcome outcome = await _attemptRestore(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (outcome == RestoreOutcome.Restored)
            {
                // Waits also when the new connection is already gone: a server that drops each one is not hammered.
                attempt = 0;
                await Task.Delay(s_monitorInterval, _time, ct).ConfigureAwait(false);
                continue;
            }

            if (outcome != RestoreOutcome.Unreachable)
            {
                _signOutLocally();
                return;
            }

            await Task.Delay(BackoffFor(attempt++), _time, ct).ConfigureAwait(false);
        }
    }
}
