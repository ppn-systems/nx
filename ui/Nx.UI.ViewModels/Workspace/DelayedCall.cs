// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// At most one call waiting to be made. When it is made, and what may ask for it, is the caller's own rule; this only
/// holds the wait, brings the call back to the UI thread and drops one that was cancelled or replaced.
/// </summary>
internal sealed class DelayedCall(TimeProvider time, Action<Action> post) : IDisposable
{
    private CancellationTokenSource? _waiting;

    /// <summary>True from <see cref="Start"/> until the call is made or cancelled.</summary>
    public bool IsWaiting => _waiting is not null;

    /// <summary>Makes <paramref name="call"/> after <paramref name="delay"/>, in place of one that waits.</summary>
    public void Start(TimeSpan delay, Action call)
    {
        this.Cancel();
        CancellationTokenSource source = new();
        _waiting = source;
        _ = this.WaitAsync(delay, call, source.Token);
    }

    /// <summary>Drops the waiting call.</summary>
    public void Cancel()
    {
        _waiting?.Cancel();
        _waiting?.Dispose();
        _waiting = null;
    }

    /// <inheritdoc />
    public void Dispose() => this.Cancel();

    private async Task WaitAsync(TimeSpan delay, Action call, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, time, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        post(() =>
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            // Not waiting any more while the call runs, so that it can ask for the next one.
            this.Cancel();
            call();
        });
    }
}
