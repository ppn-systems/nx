// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Omnichannel.Routing;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Routing;

public sealed class RoutingEligibilityTests
{
    private static readonly Guid s_a = Guid.Parse("01930000-0000-7000-8000-0000000000b1");
    private static readonly Guid s_b = Guid.Parse("01930000-0000-7000-8000-0000000000b2");
    private static readonly Guid s_c = Guid.Parse("01930000-0000-7000-8000-0000000000b3");

    private static RoutingSettings Settings(OnlinePolicy online = OnlinePolicy.PreferOnline, bool keep = true)
        => new()
        {
            ChannelAccountId = Guid.NewGuid(),
            OnlinePolicy = online,
            KeepReturningCustomerAgent = keep,
        };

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

    private static List<Guid> Agents(string letters)
        => [.. letters.Select(letter => letter switch { 'a' => s_a, 'b' => s_b, _ => s_c })];

    // Each letter of a string names one agent.
    [Theory]
    [InlineData(OnlinePolicy.OnlineOnly, "ab", "", "")]
    [InlineData(OnlinePolicy.PreferOnline, "ab", "", "ab")]
    [InlineData(OnlinePolicy.PreferOnline, "abc", "ac", "ac")]
    [InlineData(OnlinePolicy.IgnoreOnline, "ab", "", "ab")]
    public void ApplyPresence_NarrowsTheUnderCapListByPolicy(OnlinePolicy policy, string underCap, string online, string expected)
    {
        List<Guid> input = Agents(underCap);

        IReadOnlyList<Guid> result = RoutingEligibility.ApplyPresence(input, Agents(online).Contains, policy);

        Assert.Equal(Agents(expected), result);
        if (policy == OnlinePolicy.IgnoreOnline)
        {
            Assert.Same(input, result);
        }
    }

    [Theory]
    [InlineData(OnlinePolicy.PreferOnline, true, false, 0, 0, false, false)]
    [InlineData(OnlinePolicy.PreferOnline, true, true, 0, 0, true, true)]
    [InlineData(OnlinePolicy.PreferOnline, true, true, 0, 1, false, false)]
    [InlineData(OnlinePolicy.OnlineOnly, false, true, 1, 0, false, true)]
    [InlineData(OnlinePolicy.PreferOnline, false, true, 1, 0, false, false)]
    public void IsStalled_WhenNobodyCanTakeTheConversation(OnlinePolicy policy, bool keep, bool loaded, int available, int sticky, bool online, bool expected)
        => Assert.Equal(expected, RoutingEligibility.IsStalled(Settings(policy, keep), loaded, available == 0 ? [] : [s_a], sticky, _ => online));
}
