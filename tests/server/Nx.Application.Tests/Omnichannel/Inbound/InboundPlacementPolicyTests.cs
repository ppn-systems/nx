// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Omnichannel.Inbound;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbound;

/// <summary>The rule that places an inbound provider row in the per-conversation <c>seq</c> space.</summary>
public sealed class InboundPlacementPolicyTests
{
    private static readonly DateTimeOffset s_first = new(2026, 12, 21, 3, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Decide_NoStoredRow_Appends()
    {
        InboundPlacementDecision decision = InboundPlacementPolicy.Decide(s_first, null);

        Assert.Equal(InboundPlacement.Appended, decision.Placement);
        Assert.Equal(8, InboundPlacementPolicy.Allocate(decision, 7));
    }

    [Theory]
    [InlineData(1, -1)]
    [InlineData(5, -1)]
    [InlineData(0, -1)]
    [InlineData(-1, -2)]
    [InlineData(-3, -4)]
    public void Decide_SentAtBeforeFirstStored_Prepends_SeqIsMinOfFirstSeqAndZeroMinusOne(long firstSeq, long expected)
    {
        InboundPlacementDecision decision = InboundPlacementPolicy.Decide(s_first.AddMilliseconds(-1), new StoredEdge(firstSeq, s_first));

        Assert.Equal(InboundPlacement.Prepended, decision.Placement);
        Assert.Equal(expected, decision.PrependedSeq);
        Assert.Equal(expected, InboundPlacementPolicy.Allocate(decision, 99));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(60_000)]
    public void Decide_SentAtEqualOrAfterFirstStored_Appends(int offsetMs)
    {
        InboundPlacementDecision decision = InboundPlacementPolicy.Decide(s_first.AddMilliseconds(offsetMs), new StoredEdge(1, s_first));

        Assert.Equal(InboundPlacement.Appended, decision.Placement);
        Assert.Equal(4, InboundPlacementPolicy.Allocate(decision, 3));
    }
}
