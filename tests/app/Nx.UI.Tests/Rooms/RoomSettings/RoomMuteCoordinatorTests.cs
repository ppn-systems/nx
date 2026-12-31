// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Rooms.RoomSettings;
using Xunit;

namespace Nx.UI.Tests.Rooms.RoomSettings;

/// <summary>A fake clock that reports when a timer has been created, so tests wait on that signal instead of wall-clock time.</summary>
internal sealed class SignalingTimeProvider : FakeTimeProvider
{
    private readonly CountSignal _timers = new();

    public SignalingTimeProvider(DateTimeOffset start)
        : base(start)
    {
    }

    public int TimersCreated => _timers.Count;

    /// <summary>The wait of every timer, in the order they were created.</summary>
    public List<TimeSpan> Waits { get; } = [];

    public Task WaitForTimersAsync(int count) => _timers.WaitAsync(count);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ITimer timer = base.CreateTimer(callback, state, dueTime, period);
        this.Waits.Add(dueTime);
        _timers.Increment();
        return timer;
    }
}

/// <summary>A counter whose waiters complete when it reaches a target; the timeout only guards against a hung test.</summary>
internal sealed class CountSignal
{
    private readonly Lock _gate = new();
    private readonly List<(int Target, TaskCompletionSource Source)> _waiters = [];
    private int _count;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _count;
            }
        }
    }

    public void Increment()
    {
        List<TaskCompletionSource> ready = [];
        lock (_gate)
        {
            _count++;
            for (int i = _waiters.Count - 1; i >= 0; i--)
            {
                if (_waiters[i].Target <= _count)
                {
                    ready.Add(_waiters[i].Source);
                    _waiters.RemoveAt(i);
                }
            }
        }

        foreach (TaskCompletionSource source in ready)
        {
            _ = source.TrySetResult();
        }
    }

    public Task WaitAsync(int target)
    {
        TaskCompletionSource source = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_count >= target)
            {
                return Task.CompletedTask;
            }

            _waiters.Add((target, source));
        }

        return source.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}

[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomMuteCoordinatorTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlyList<ConversationRoomItem> s_none = [];

    private sealed class FakeStore : IRoomMuteStore
    {
        public List<DateTimeOffset> Deadlines { get; } = [];

        public CountSignal Expire { get; } = new();

        public int ApplyCalls { get; private set; }

        public bool ApplyResult { get; set; }

        public bool ApplyPreferences(IReadOnlyList<ConversationRoomItem> fresh)
        {
            this.ApplyCalls++;
            return this.ApplyResult;
        }

        public bool ExpireMutes(DateTimeOffset nowUtc)
        {
            bool changed = this.Deadlines.RemoveAll(d => d <= nowUtc) > 0;
            this.Expire.Increment();
            return changed;
        }

        public DateTimeOffset? NextMuteExpiry()
            => this.Deadlines.Count == 0 ? null : this.Deadlines.Min();
    }

    private sealed class Rig : IDisposable
    {
        public Rig() => this.Coordinator = new RoomMuteCoordinator(this.Session, this.Store, this.Time, a => a(), this.Changed.Increment);

        public SignalingTimeProvider Time { get; } = new(s_now);

        public IRoomPreferenceWorkspaceSession Session { get; } = Substitute.For<IRoomPreferenceWorkspaceSession>();

        public FakeStore Store { get; } = new();

        public RoomMuteCoordinator Coordinator { get; }

        public CountSignal Changed { get; } = new();

        public void Dispose() => this.Coordinator.Dispose();
    }

    [Fact]
    public async Task Rearm_ArmsOneTimerAtTheEarliestExpiry_AndExpiresThroughPost()
    {
        using Rig r = new();
        r.Store.Deadlines.AddRange([s_now.AddMinutes(30), s_now.AddMinutes(10), s_now.AddMinutes(20)]);

        r.Coordinator.Rearm();
        Assert.Equal(1, r.Time.TimersCreated);
        r.Time.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        Assert.Equal(0, r.Store.Expire.Count);

        r.Time.Advance(TimeSpan.FromSeconds(1));
        await r.Changed.WaitAsync(1).ConfigureAwait(true);
        Assert.Equal(1, r.Store.Expire.Count);
        await r.Time.WaitForTimersAsync(2).ConfigureAwait(true);

        r.Time.Advance(TimeSpan.FromMinutes(10));
        await r.Changed.WaitAsync(2).ConfigureAwait(true);
        Assert.Equal(2, r.Store.Expire.Count);
    }

    [Fact]
    public async Task Tick_WithTwoEnds_HandlesTheSecondAtItsTime_AndStopsTicking()
    {
        using Rig r = new();
        r.Store.Deadlines.AddRange([s_now.AddMinutes(10), s_now.AddMinutes(20)]);
        r.Coordinator.Rearm();

        // The tick arms before it expires, so the ended mute costs one wait of a second, which then arms the second end.
        r.Time.Advance(TimeSpan.FromMinutes(10));
        await r.Time.WaitForTimersAsync(2).ConfigureAwait(true);
        await r.Store.Expire.WaitAsync(1).ConfigureAwait(true);
        r.Time.Advance(TimeSpan.FromSeconds(1));
        await r.Time.WaitForTimersAsync(3).ConfigureAwait(true);
        await r.Store.Expire.WaitAsync(2).ConfigureAwait(true);

        r.Time.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        await r.Changed.WaitAsync(2).ConfigureAwait(true);
        await r.Time.WaitForTimersAsync(4).ConfigureAwait(true);
        r.Time.Advance(TimeSpan.FromSeconds(1));
        await r.Store.Expire.WaitAsync(4).ConfigureAwait(true);

        TimeSpan second = TimeSpan.FromSeconds(1);
        Assert.Equal([TimeSpan.FromMinutes(10), second, TimeSpan.FromMinutes(10) - second, second], r.Time.Waits);
        Assert.Empty(r.Store.Deadlines);
    }

    [Fact]
    public async Task Rearm_Twice_OnlyTheLastTimerFires()
    {
        using Rig r = new();
        r.Store.Deadlines.Add(s_now.AddMinutes(10));
        r.Coordinator.Rearm();
        r.Store.Deadlines.Clear();
        r.Store.Deadlines.Add(s_now.AddMinutes(20));
        r.Coordinator.Rearm();
        Assert.Equal(2, r.Time.TimersCreated);

        r.Time.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(0, r.Store.Expire.Count);

        r.Time.Advance(TimeSpan.FromMinutes(10));
        await r.Store.Expire.WaitAsync(1).ConfigureAwait(true);
        Assert.Equal(1, r.Store.Expire.Count);
    }

    [Fact]
    public void Rearm_NoTimedMutes_NeverCallsExpire()
    {
        using Rig r = new();

        r.Coordinator.Rearm();
        r.Time.Advance(TimeSpan.FromDays(2));

        Assert.Equal(0, r.Time.TimersCreated);
        Assert.Equal(0, r.Store.Expire.Count);
    }

    [Fact]
    public async Task Rearm_ExpiryBeyondOneDay_ClampsToOneDayThenRearms()
    {
        using Rig r = new();
        r.Store.Deadlines.Add(s_now.AddDays(3));

        r.Coordinator.Rearm();
        r.Time.Advance(TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1));
        Assert.Equal(0, r.Store.Expire.Count);

        // A tick arms the next timer before it expires, so the timer's signal says nothing about the expiry yet.
        r.Time.Advance(TimeSpan.FromSeconds(1));
        await r.Time.WaitForTimersAsync(2).ConfigureAwait(true);
        await r.Store.Expire.WaitAsync(1).ConfigureAwait(true);
        Assert.Equal(1, r.Store.Expire.Count);

        r.Time.Advance(TimeSpan.FromHours(24));
        await r.Time.WaitForTimersAsync(3).ConfigureAwait(true);
        await r.Store.Expire.WaitAsync(2).ConfigureAwait(true);
        Assert.Equal(2, r.Store.Expire.Count);

        r.Time.Advance(TimeSpan.FromHours(24));
        await r.Changed.WaitAsync(1).ConfigureAwait(true);
        Assert.Equal(3, r.Store.Expire.Count);

        // Read once the last tick has raised it: the two ticks before the mute's end raised nothing.
        Assert.Equal(1, r.Changed.Count);
    }

    [Fact]
    public async Task Rearm_PastTimestamp_WaitsAtLeastOneSecond()
    {
        using Rig r = new();
        r.Store.Deadlines.Add(s_now.AddMinutes(-1));

        r.Coordinator.Rearm();
        r.Time.Advance(TimeSpan.FromMilliseconds(999));
        Assert.Equal(0, r.Store.Expire.Count);

        r.Time.Advance(TimeSpan.FromMilliseconds(1));
        await r.Store.Expire.WaitAsync(1).ConfigureAwait(true);
        Assert.Equal(1, r.Store.Expire.Count);
    }

    [Fact]
    public void PreferencesChanged_Merged_RaisesOnChangedOnce()
    {
        using Rig r = new();
        r.Store.ApplyResult = true;

        r.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(s_none);

        Assert.Equal(1, r.Store.ApplyCalls);
        Assert.Equal(1, r.Changed.Count);
    }

    [Fact]
    public void PreferencesChanged_NothingChanged_DoesNotRaiseOnChanged()
    {
        using Rig r = new();

        r.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(s_none);

        Assert.Equal(1, r.Store.ApplyCalls);
        Assert.Equal(0, r.Changed.Count);
    }

    [Fact]
    public void Dispose_CancelsTimerAndUnsubscribes()
    {
        Rig r = new();
        r.Store.Deadlines.Add(s_now.AddMinutes(1));
        r.Coordinator.Rearm();

        r.Dispose();
        r.Time.Advance(TimeSpan.FromMinutes(5));
        r.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(s_none);

        Assert.Equal(0, r.Store.Expire.Count);
        Assert.Equal(0, r.Store.ApplyCalls);
    }
}
