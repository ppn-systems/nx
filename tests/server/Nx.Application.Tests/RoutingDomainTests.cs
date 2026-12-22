// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Omnichannel.Routing;
using Xunit;

namespace Nx.Application.Tests;

public sealed class RoutingDomainTests
{
    private static readonly Guid s_a = Guid.Parse("01930000-0000-7000-8000-0000000000a1");
    private static readonly Guid s_b = Guid.Parse("01930000-0000-7000-8000-0000000000a2");
    private static readonly Guid s_c = Guid.Parse("01930000-0000-7000-8000-0000000000a3");

    [Fact]
    public void WorkingHours_EmptySchedule_IsAlwaysWithin()
        => Assert.True(WorkingHoursCalculator.IsWithin(DateTimeOffset.UtcNow, 420, []));

    [Fact]
    public void WorkingHours_SameDayRange_IncludesStartExcludesEnd()
    {
        WorkingDay[] monday = [new WorkingDay(1, 9 * 60, 17 * 60)];

        // Monday 2026-12-14 09:00 local (UTC+7) is 02:00 UTC.
        Assert.True(WorkingHoursCalculator.IsWithin(new DateTimeOffset(2026, 12, 14, 2, 0, 0, TimeSpan.Zero), 420, monday));
        Assert.True(WorkingHoursCalculator.IsWithin(new DateTimeOffset(2026, 12, 14, 9, 59, 0, TimeSpan.Zero), 420, monday));
        Assert.False(WorkingHoursCalculator.IsWithin(new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero), 420, monday));
        Assert.False(WorkingHoursCalculator.IsWithin(new DateTimeOffset(2026, 12, 14, 1, 59, 0, TimeSpan.Zero), 420, monday));
    }

    [Fact]
    public void WorkingHours_Utc7DayBoundary_UsesTheLocalDay()
    {
        WorkingDay[] monday = [new WorkingDay(1, 0, 8 * 60)];

        // Sunday 2026-12-13 20:00 UTC is already Monday 03:00 in UTC+7.
        Assert.True(WorkingHoursCalculator.IsWithin(new DateTimeOffset(2026, 12, 13, 20, 0, 0, TimeSpan.Zero), 420, monday));
        // The same instant evaluated at UTC is still Sunday.
        Assert.False(WorkingHoursCalculator.IsWithin(new DateTimeOffset(2026, 12, 13, 20, 0, 0, TimeSpan.Zero), 0, monday));
    }

    [Fact]
    public void WorkingHours_OvernightShift_ContinuesOnTheNextWeekday()
    {
        // Friday 22:00 to Saturday 06:00.
        WorkingDay[] night = [new WorkingDay(5, 22 * 60, 6 * 60)];

        // Friday 2026-12-18 23:00 UTC is Saturday 06:00 in UTC+7: the shift already ended.
        Assert.False(WorkingHoursCalculator.IsWithin(new DateTimeOffset(2026, 12, 18, 23, 0, 0, TimeSpan.Zero), 420, night));
        // Friday 15:30 UTC is Friday 22:30 local: inside.
        Assert.True(WorkingHoursCalculator.IsWithin(new DateTimeOffset(2026, 12, 18, 15, 30, 0, TimeSpan.Zero), 420, night));
        // Friday 20:00 UTC is Saturday 03:00 local: inside the tail of the shift.
        Assert.True(WorkingHoursCalculator.IsWithin(new DateTimeOffset(2026, 12, 18, 20, 0, 0, TimeSpan.Zero), 420, night));
        // Saturday 22:00 UTC is Sunday 05:00 local: the Saturday tail does not apply to a Friday shift.
        Assert.False(WorkingHoursCalculator.IsWithin(new DateTimeOffset(2026, 12, 19, 22, 0, 0, TimeSpan.Zero), 420, night));
    }

    [Fact]
    public void WeightedCycle_Refill_OrdersBySortOrderAndKeepsWeights()
    {
        IReadOnlyList<CycleSlot> cycle = WeightedCycle.Refill(
            [new RoutingAgent(s_b, 2, 1), new RoutingAgent(s_a, 3, 0), new RoutingAgent(s_c, 1, 2)],
            shuffle: false);

        Assert.Equal([s_a, s_b, s_c], cycle.Select(static c => c.MemberId));
        Assert.Equal([3, 2, 1], cycle.Select(static c => c.Remaining));
        Assert.Equal([0, 1, 2], cycle.Select(static c => c.Position));
    }

    [Fact]
    public void WeightedCycle_Shuffle_KeepsEveryMemberExactlyOnce()
    {
        IReadOnlyList<CycleSlot> cycle = WeightedCycle.Refill(
            [new RoutingAgent(s_a, 1, 0), new RoutingAgent(s_b, 1, 1), new RoutingAgent(s_c, 1, 2)],
            shuffle: true,
            new Random(42));

        Assert.Equal(3, cycle.Count);
        Assert.Equal(3, cycle.Select(static c => c.MemberId).Distinct().Count());
        Assert.All([s_a, s_b, s_c], id => Assert.Contains(cycle, c => c.MemberId == id));
        Assert.Equal([0, 1, 2], cycle.Select(static c => c.Position));
    }

    [Fact]
    public void WeightedCycle_Pick_SkipsIneligibleAndExhaustedSlots()
    {
        CycleSlot[] cycle = [new CycleSlot(s_a, 0, 0), new CycleSlot(s_b, 1, 2), new CycleSlot(s_c, 2, 1)];

        Assert.Equal(s_b, WeightedCycle.Pick(cycle, [s_a, s_b, s_c]));
        Assert.Equal(s_c, WeightedCycle.Pick(cycle, [s_a, s_c]));
        Assert.Null(WeightedCycle.Pick(cycle, [s_a]));
    }

    [Theory]
    [InlineData(VisibilityMode.All, false, true, true)]
    [InlineData(VisibilityMode.AssignedAndUnassigned, false, true, true)]
    [InlineData(VisibilityMode.AssignedOnly, false, false, true)]
    public void Visibility_UnassignedAndForeignConversations(VisibilityMode mode, bool canSeeAll, bool unassignedVisible, bool ownVisible)
    {
        Assert.Equal(unassignedVisible || canSeeAll, VisibilityPolicy.CanSee(mode, canSeeAll, [], s_a) || mode == VisibilityMode.All);
        Assert.Equal(ownVisible, VisibilityPolicy.CanSee(mode, canSeeAll, [s_a], s_a));
        Assert.Equal(mode == VisibilityMode.All, VisibilityPolicy.CanSee(mode, canSeeAll, [s_b], s_a));
        Assert.True(VisibilityPolicy.CanSee(VisibilityMode.AssignedOnly, canSeeAll: true, [s_b], s_a));
    }
}
