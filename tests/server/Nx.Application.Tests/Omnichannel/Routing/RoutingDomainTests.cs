// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Routing;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Routing;

public sealed class RoutingDomainTests
{
    private static readonly Guid s_a = Guid.Parse("01930000-0000-7000-8000-0000000000a1");
    private static readonly Guid s_b = Guid.Parse("01930000-0000-7000-8000-0000000000a2");
    private static readonly Guid s_c = Guid.Parse("01930000-0000-7000-8000-0000000000a3");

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

    [Theory]
    [InlineData(SystemRoleCatalog.OwnerSlug, true)]
    [InlineData(SystemRoleCatalog.SupervisorSlug, true)]
    [InlineData(SystemRoleCatalog.OmniAgentSlug, false)]
    [InlineData(SystemRoleCatalog.MemberSlug, false)]
    public void SeesEveryConversation_OnlyWhoeverMayAssign(string role, bool sees)
    {
        EffectivePermissionSet permissions = EffectivePermissionSet.FromDefinitions(
            [.. SystemRoleCatalog.CreateSystemRoles(OrganizationId.NewVersion7(), DateTimeOffset.UnixEpoch).Where(r => r.Slug == role)]);

        Assert.Equal(sees, permissions.SeesEveryConversation());
    }
}
