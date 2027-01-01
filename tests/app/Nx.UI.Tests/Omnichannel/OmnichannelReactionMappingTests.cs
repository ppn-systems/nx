// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Pins how customer and agent reactions of a snapshot render as chips.</summary>
public sealed class OmnichannelReactionMappingTests
{
    public static TheoryData<Reaction, string> Kinds => new()
    {
        { Reaction.Like, "\U0001F44D" },
        { Reaction.Heart, "\u2764\uFE0F" },
        { Reaction.Haha, "\U0001F606" },
        { Reaction.Wow, "\U0001F62E" },
        { Reaction.Cry, "\U0001F62D" },
        { Reaction.Angry, "\U0001F621" },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void MapMessage_EachCustomerKind_RendersItsOwnEmoji(Reaction kind, string emoji)
        => Assert.Equal(new ReactionSummaryItem(emoji, 1, false), Assert.Single(ChannelSnapshots.Map(Snapshot(customer: kind)).Reactions));

    [Fact]
    public void MapMessage_CustomerAndAgent_RenderTwoChips()
        => Assert.Equal(
            [new ReactionSummaryItem("\U0001F62E", 1, false), new ReactionSummaryItem("\u2764\uFE0F", 1, true)],
            ChannelSnapshots.Map(Snapshot(customer: Reaction.Wow, agent: Reaction.Heart)).Reactions);

    [Fact]
    public void MapMessage_None_RendersNoChip()
        => Assert.Empty(ChannelSnapshots.Map(Snapshot()).Reactions);

    [Fact]
    public void MapMessage_RecalledOrNote_RendersNoChip()
    {
        Assert.Empty(ChannelSnapshots.Map(Snapshot(customer: Reaction.Like, agent: Reaction.Heart, recalled: true)).Reactions);
        Assert.Empty(ChannelSnapshots.Map(Snapshot(customer: Reaction.Like, agent: Reaction.Heart, direction: MessageDirection.InternalNote)).Reactions);
    }

    private static ChannelMessageSnapshot Snapshot(
        Reaction customer = Reaction.None,
        Reaction agent = Reaction.None,
        bool recalled = false,
        MessageDirection direction = MessageDirection.Inbound)
        => ChannelSnapshots.Msg(Guid.NewGuid(), 1, direction: direction) with { CustomerReaction = customer, AgentReaction = agent, IsRecalled = recalled };
}
