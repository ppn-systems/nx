// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Nx.UI.Tests.Fixtures.Threading;

/// <summary>
/// A <see cref="FakeTimeProvider"/> that can tell how many timers live and how many fired, and can let time pass while
/// none fires.
/// </summary>
internal sealed class CountingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
{
    private int _live;
    private int _fired;

    public int Live => _live;

    public TimeSpan Slept { get; set; }

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + this.Slept;

    /// <summary>
    /// Advances and fails when a timer fired. What a view model does after a timer is posted from the pool, so there is
    /// no point to wait for; only a timer that never fired is sure to post nothing.
    /// </summary>
    public void AssertNoTimerFires(TimeSpan time)
    {
        int fired = _fired;
        this.Advance(time);
        Assert.Equal(fired, _fired);
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        _ = Interlocked.Increment(ref _live);

        void Count(object? argument)
        {
            _ = Interlocked.Increment(ref _fired);
            callback(argument);
        }

        return new Counted(this, base.CreateTimer(Count, state, dueTime, period));
    }

    private sealed class Counted(CountingTimeProvider owner, ITimer timer) : ITimer
    {
        private int _disposed;

        public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _ = Interlocked.Decrement(ref owner._live);
            }

            timer.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            this.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
