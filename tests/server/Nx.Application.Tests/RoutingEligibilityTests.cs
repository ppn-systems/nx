// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Omnichannel.Routing;
using Xunit;

namespace Nx.Application.Tests;

public sealed class RoutingEligibilityTests
{
    private static readonly Guid s_a = Guid.Parse("01930000-0000-7000-8000-0000000000b1");
    private static readonly Guid s_b = Guid.Parse("01930000-0000-7000-8000-0000000000b2");
    private static readonly Guid s_c = Guid.Parse("01930000-0000-7000-8000-0000000000b3");

    // Monday 2026-12-14 04:00 UTC = 11:00 local (UTC+7); Sunday 2026-12-13 04:00 UTC.
    private static readonly DateTimeOffset s_monday = new(2026, 12, 14, 4, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_sunday = new(2026, 12, 13, 4, 0, 0, TimeSpan.Zero);

    private static RoutingSettings Settings(
        OnlinePolicy online = OnlinePolicy.PreferOnline,
        bool useHours = false,
        OffHoursPolicy off = OffHoursPolicy.Queue,
        bool keep = true)
        => new()
        {
            ChannelAccountId = Guid.NewGuid(),
            OnlinePolicy = online,
            UseWorkingHours = useHours,
            OffHoursPolicy = off,
            KeepReturningCustomerAgent = keep,
            UtcOffsetMinutes = 420,
            WorkingDays = [new WorkingDay(1, 9 * 60, 17 * 60)],
        };

    [Fact]
    public void TryResolveOnlineOnly_WithinHours_FollowsOnlinePolicy()
    {
        Assert.True(RoutingEligibility.TryResolveOnlineOnly(Settings(OnlinePolicy.OnlineOnly, useHours: true), s_monday, out bool onlyA));
        Assert.True(onlyA);
        Assert.True(RoutingEligibility.TryResolveOnlineOnly(Settings(OnlinePolicy.PreferOnline, useHours: true), s_monday, out bool onlyB));
        Assert.False(onlyB);
    }

    [Fact]
    public void TryResolveOnlineOnly_OffHoursQueue_ReturnsFalse()
        => Assert.False(RoutingEligibility.TryResolveOnlineOnly(Settings(useHours: true, off: OffHoursPolicy.Queue), s_sunday, out _));

    [Fact]
    public void TryResolveOnlineOnly_OffHoursOnlineOnly_ForcesOnlineOnly()
    {
        Assert.True(RoutingEligibility.TryResolveOnlineOnly(
            Settings(OnlinePolicy.PreferOnline, useHours: true, off: OffHoursPolicy.OnlineOnly), s_sunday, out bool onlineOnly));
        Assert.True(onlineOnly);
    }

    [Fact]
    public void OrderPool_SortsBySortOrderThenMemberId_AndDoesNotMutateInput()
    {
        RoutingAgent[] input =
        [
            new(s_c, 1, 2),
            new(s_b, 1, 1),
            new(s_a, 1, 1),
        ];

        List<RoutingAgent> ordered = RoutingEligibility.OrderPool(input);

        Assert.Equal([s_a, s_b, s_c], ordered.Select(static x => x.MemberId));
        Assert.Equal([s_c, s_b, s_a], input.Select(static x => x.MemberId));
    }

    public static TheoryData<AgentAvailability, bool> StatusAndKeep()
    {
        TheoryData<AgentAvailability, bool> data = [];
        foreach (AgentAvailability status in Enum.GetValues<AgentAvailability>())
        {
            data.Add(status, false);
            data.Add(status, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(StatusAndKeep))]
    public void NeedsMemberStatusLookup_Matrix(AgentAvailability status, bool keep)
        => Assert.Equal(
            status == AgentAvailability.Available || (keep && status != AgentAvailability.Locked),
            RoutingEligibility.NeedsMemberStatusLookup(status, keep));

    [Theory]
    [MemberData(nameof(StatusAndKeep))]
    public void IsStickyEligible_Matrix(AgentAvailability status, bool keep)
        => Assert.Equal(keep && status != AgentAvailability.Locked, RoutingEligibility.IsStickyEligible(status, keep));

    [Fact]
    public void PickSticky_ReturnsFirstEligiblePreviousAssignee_InOrder()
    {
        HashSet<Guid> eligible = [s_b, s_c];
        Assert.Equal(s_b, RoutingEligibility.PickSticky([s_a, s_b, s_c], eligible));
    }

    [Fact]
    public void PickSticky_NoneEligible_ReturnsNull()
        => Assert.Null(RoutingEligibility.PickSticky([s_a, s_b], new HashSet<Guid> { s_c }));

    [Fact]
    public void FilterUnderUnrepliedCap_ZeroCap_ReturnsSameInstance()
    {
        List<Guid> available = [s_a, s_b];
        Assert.Same(available, RoutingEligibility.FilterUnderUnrepliedCap(available, [new AgentLoad(s_a, 99)], 0));
    }

    [Fact]
    public void FilterUnderUnrepliedCap_DropsAgentsAtOrOverCap_KeepsAgentsWithoutLoadRow()
    {
        List<Guid> result = RoutingEligibility.FilterUnderUnrepliedCap(
            [s_a, s_b, s_c],
            [new AgentLoad(s_a, 2), new AgentLoad(s_b, 1)],
            2);

        Assert.Equal([s_b, s_c], result);
    }

    [Fact]
    public void ApplyPresence_OnlineOnly_NobodyOnline_ReturnsEmpty()
        => Assert.Empty(RoutingEligibility.ApplyPresence([s_a, s_b], static _ => false, true, OnlinePolicy.OnlineOnly));

    [Fact]
    public void ApplyPresence_PreferOnline_NobodyOnline_FallsBackToUnderCap()
        => Assert.Equal([s_a, s_b], RoutingEligibility.ApplyPresence([s_a, s_b], static _ => false, false, OnlinePolicy.PreferOnline));

    [Fact]
    public void ApplyPresence_PreferOnline_SomeOnline_ReturnsOnlineInOrder()
        => Assert.Equal([s_a, s_c], RoutingEligibility.ApplyPresence([s_a, s_b, s_c], id => id != s_b, false, OnlinePolicy.PreferOnline));

    [Fact]
    public void ApplyPresence_OtherPolicy_ReturnsUnderCapUnchanged()
    {
        List<Guid> underCap = [s_a, s_b];
        Assert.Same(underCap, RoutingEligibility.ApplyPresence(underCap, static _ => false, false, OnlinePolicy.IgnoreOnline));
    }

    [Fact]
    public void IsStalled_OffHoursQueue_True()
        => Assert.True(RoutingEligibility.IsStalled(Settings(useHours: true, off: OffHoursPolicy.Queue), s_sunday, false, [s_a], 1, static _ => true));

    [Fact]
    public void IsStalled_EligibleNotLoaded_False()
        => Assert.False(RoutingEligibility.IsStalled(Settings(), s_monday, false, [], 0, static _ => false));

    [Fact]
    public void IsStalled_NoAvailableNoSticky_True()
        => Assert.True(RoutingEligibility.IsStalled(Settings(), s_monday, true, [], 0, static _ => true));

    [Fact]
    public void IsStalled_StickyPossible_False()
        => Assert.False(RoutingEligibility.IsStalled(Settings(keep: true), s_monday, true, [], 1, static _ => false));

    [Fact]
    public void IsStalled_OnlineOnlyNobodyOnline_True()
        => Assert.True(RoutingEligibility.IsStalled(Settings(OnlinePolicy.OnlineOnly, keep: false), s_monday, true, [s_a], 0, static _ => false));
}
