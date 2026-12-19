// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomMuteCoordinatorTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlyList<ConversationRoomItem> s_none = [];

    private sealed class FakeStore : IRoomMuteStore
    {
        public List<DateTimeOffset> Deadlines { get; } = [];

        public int ExpireCalls { get; private set; }

        public int ApplyCalls { get; private set; }

        public bool ApplyResult { get; set; }

        public bool ApplyPreferences(IReadOnlyList<ConversationRoomItem> fresh)
        {
            this.ApplyCalls++;
            return this.ApplyResult;
        }

        public bool ExpireMutes(DateTimeOffset nowUtc)
        {
            this.ExpireCalls++;
            return this.Deadlines.RemoveAll(d => d <= nowUtc) > 0;
        }

        public DateTimeOffset? NextMuteExpiry(DateTimeOffset nowUtc)
            => this.Deadlines.Count == 0 ? null : this.Deadlines.Min();
    }

    private sealed class Rig : IDisposable
    {
        public Rig() => this.Coordinator = new RoomMuteCoordinator(this.Session, this.Store, this.Time, a => a(), () => this.Changed++);

        public FakeTimeProvider Time { get; } = new(s_now);

        public IRoomPreferenceWorkspaceSession Session { get; } = Substitute.For<IRoomPreferenceWorkspaceSession>();

        public FakeStore Store { get; } = new();

        public RoomMuteCoordinator Coordinator { get; }

        public int Changed { get; private set; }

        public void Dispose() => this.Coordinator.Dispose();

        public async Task AdvanceAsync(TimeSpan by)
        {
            this.Time.Advance(by);
            for (int i = 0; i < 25; i++)
            {
                await Task.Delay(2).ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public async Task Rearm_ArmsOneTimerAtTheEarliestExpiry_AndExpiresThroughPost()
    {
        using Rig r = new();
        r.Store.Deadlines.AddRange([s_now.AddMinutes(30), s_now.AddMinutes(10), s_now.AddMinutes(20)]);

        r.Coordinator.Rearm();
        await r.AdvanceAsync(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        Assert.Equal(0, r.Store.ExpireCalls);

        await r.AdvanceAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        Assert.Equal(1, r.Store.ExpireCalls);
        Assert.Equal(1, r.Changed);

        await r.AdvanceAsync(TimeSpan.FromMinutes(10)).ConfigureAwait(true);
        Assert.Equal(2, r.Store.ExpireCalls);
        Assert.Equal(2, r.Changed);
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

        await r.AdvanceAsync(TimeSpan.FromMinutes(10)).ConfigureAwait(true);
        Assert.Equal(0, r.Store.ExpireCalls);

        await r.AdvanceAsync(TimeSpan.FromMinutes(10)).ConfigureAwait(true);
        Assert.Equal(1, r.Store.ExpireCalls);
    }

    [Fact]
    public async Task Rearm_NoTimedMutes_NeverCallsExpire()
    {
        using Rig r = new();

        r.Coordinator.Rearm();
        await r.AdvanceAsync(TimeSpan.FromDays(2)).ConfigureAwait(true);

        Assert.Equal(0, r.Store.ExpireCalls);
    }

    [Fact]
    public async Task Rearm_ExpiryBeyondOneDay_ClampsToOneDayThenRearms()
    {
        using Rig r = new();
        r.Store.Deadlines.Add(s_now.AddDays(3));

        r.Coordinator.Rearm();
        await r.AdvanceAsync(TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        Assert.Equal(0, r.Store.ExpireCalls);

        await r.AdvanceAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        Assert.Equal(1, r.Store.ExpireCalls);
        Assert.Equal(0, r.Changed);

        await r.AdvanceAsync(TimeSpan.FromHours(24)).ConfigureAwait(true);
        Assert.Equal(2, r.Store.ExpireCalls);

        await r.AdvanceAsync(TimeSpan.FromHours(24)).ConfigureAwait(true);
        Assert.Equal(3, r.Store.ExpireCalls);
        Assert.Equal(1, r.Changed);
    }

    [Fact]
    public async Task Rearm_PastTimestamp_WaitsAtLeastOneSecond()
    {
        using Rig r = new();
        r.Store.Deadlines.Add(s_now.AddMinutes(-1));

        r.Coordinator.Rearm();
        await r.AdvanceAsync(TimeSpan.FromMilliseconds(999)).ConfigureAwait(true);
        Assert.Equal(0, r.Store.ExpireCalls);

        await r.AdvanceAsync(TimeSpan.FromMilliseconds(1)).ConfigureAwait(true);
        Assert.Equal(1, r.Store.ExpireCalls);
    }

    [Fact]
    public void PreferencesChanged_Merged_RaisesOnChangedOnce()
    {
        using Rig r = new();
        r.Store.ApplyResult = true;

        r.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(s_none);

        Assert.Equal(1, r.Store.ApplyCalls);
        Assert.Equal(1, r.Changed);
    }

    [Fact]
    public void PreferencesChanged_NothingChanged_DoesNotRaiseOnChanged()
    {
        using Rig r = new();

        r.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(s_none);

        Assert.Equal(1, r.Store.ApplyCalls);
        Assert.Equal(0, r.Changed);
    }

    [Fact]
    public async Task Dispose_CancelsTimerAndUnsubscribes()
    {
        Rig r = new();
        r.Store.Deadlines.Add(s_now.AddMinutes(1));
        r.Coordinator.Rearm();

        r.Dispose();
        await r.AdvanceAsync(TimeSpan.FromMinutes(5)).ConfigureAwait(true);
        r.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(s_none);

        Assert.Equal(0, r.Store.ExpireCalls);
        Assert.Equal(0, r.Store.ApplyCalls);
    }
}
