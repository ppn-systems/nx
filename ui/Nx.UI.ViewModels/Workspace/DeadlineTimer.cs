// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// One timer set for the next moment something ends, and none while nothing can. <paramref name="maxDelay"/> bounds how
/// long a sleeping computer or a changed clock can leave a moment unnoticed.
/// With <paramref name="armFirst"/> a tick arms the next timer before <paramref name="due"/> looks at the clock, for a
/// <paramref name="next"/> that no longer names a moment once it has passed: armed afterwards, one that passed while
/// <paramref name="due"/> ran would have no timer. A <paramref name="next"/> that names a moment until <paramref name="due"/>
/// has dealt with it must not arm first, or it arms for the one being dealt with.
/// </summary>
internal sealed class DeadlineTimer(
    TimeProvider time,
    Action<Action> post,
    Func<DateTimeOffset?> next,
    Action due,
    TimeSpan maxDelay,
    bool armFirst = false) : IDisposable
{
    private static readonly TimeSpan s_minDelay = TimeSpan.FromSeconds(1);

    private CancellationTokenSource? _timer;
    private bool _disposed;

    /// <summary>Cancels the previous timer and arms one for the next moment, if any.</summary>
    public void Rearm()
    {
        this.Cancel();
        if (_disposed || next() is not { } at)
        {
            return;
        }

        DateTimeOffset now = time.GetUtcNow();
        TimeSpan delay = at <= now ? s_minDelay : at - now;
        delay = delay < s_minDelay ? s_minDelay : (delay > maxDelay ? maxDelay : delay);
        CancellationTokenSource source = new();
        _timer = source;
        _ = this.WaitAsync(delay, source.Token);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        this.Cancel();
    }

    private void Cancel()
    {
        _timer?.Cancel();
        _timer?.Dispose();
        _timer = null;
    }

    private async Task WaitAsync(TimeSpan delay, CancellationToken token)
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

            if (armFirst)
            {
                this.Rearm();
                due();
            }
            else
            {
                due();
                this.Rearm();
            }
        });
    }
}
