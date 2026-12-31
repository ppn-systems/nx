// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Domain.Omnichannel.Routing;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Routing;

public sealed class AutoAssignPickerTests
{
    private static readonly Guid s_a = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid s_b = new("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid s_c = new("00000000-0000-0000-0000-00000000000c");
    private static readonly DateTimeOffset s_now = new(2026, 12, 22, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PickLeastLoaded_UnderTheCap_PicksTheAgentWithRoom()
    {
        Assert.Equal(s_b, Pick([s_a, s_b], [new(s_a, 2), new(s_b, 1)], [], cap: 2));
        Assert.Null(Pick([s_a, s_b], [new(s_a, 2), new(s_b, 2)], [], cap: 2));
    }

    [Fact]
    public void PickLeastLoaded_UnlimitedCap_PicksTheFewestUnreplied_AndAMemberWithoutARowHasNone()
    {
        Assert.Equal(s_b, Pick([s_a, s_b], [new(s_a, 9), new(s_b, 7)], [], cap: 0));
        Assert.Equal(s_c, Pick([s_a, s_c], [new(s_a, 1)], [], cap: 0));
    }

    [Fact]
    public void PickLeastLoaded_EqualLoad_PicksTheAgentAssignedLongestAgo()
        => Assert.Equal(
            s_b,
            Pick([s_a, s_b], [new(s_a, 1), new(s_b, 1)], [Agent(s_a, s_now), Agent(s_b, s_now.AddMinutes(-5))], cap: 0));

    [Fact]
    public void PickLeastLoaded_EqualLoad_PicksTheNeverAssignedAgentFirst()
        => Assert.Equal(s_b, Pick([s_a, s_b], [], [Agent(s_a, s_now.AddDays(-30)), Agent(s_b, null)], cap: 0));

    [Fact]
    public void PickLeastLoaded_FullTie_KeepsTheCandidateOrder()
        => Assert.Equal(s_c, Pick([s_c, s_a], [], [Agent(s_a, null), Agent(s_c, null)], cap: 0));

    [Fact]
    public void PickLeastLoaded_NobodyEligible_ReturnsNull()
    {
        Assert.Null(Pick([s_a, s_b], [new(s_a, 1), new(s_b, 3)], [], cap: 1));
        Assert.Null(Pick([], [], [], cap: 0));
    }

    private static RoutingAgent Agent(Guid member, DateTimeOffset? lastAssigned) => new(member, Weight: 1, SortOrder: 0, lastAssigned);

    private static Guid? Pick(List<Guid> candidates, AgentLoad[] loads, RoutingAgent[] pool, int cap)
        => AutoAssignPicker.PickLeastLoaded(candidates, loads, pool, cap);
}
