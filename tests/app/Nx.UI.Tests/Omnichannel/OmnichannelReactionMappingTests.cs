// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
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
        => Assert.Equal(new ReactionSummaryItem(emoji, 1, false), Assert.Single(Map(Snapshot(customer: kind)).Reactions));

    [Theory]
    [MemberData(nameof(Kinds))]
    public void MapMessage_EachAgentKind_RendersItsOwnEmojiReactedByMe(Reaction kind, string emoji)
        => Assert.Equal(new ReactionSummaryItem(emoji, 1, true), Assert.Single(Map(Snapshot(agent: kind)).Reactions));

    [Fact]
    public void MapMessage_CustomerAndAgent_RenderTwoChips()
        => Assert.Equal(
            [new ReactionSummaryItem("\U0001F62E", 1, false), new ReactionSummaryItem("\u2764\uFE0F", 1, true)],
            Map(Snapshot(customer: Reaction.Wow, agent: Reaction.Heart)).Reactions);

    [Fact]
    public void MapMessage_None_RendersNoChip()
        => Assert.Empty(Map(Snapshot()).Reactions);

    [Fact]
    public void MapMessage_RecalledOrNote_RendersNoChip()
    {
        Assert.Empty(Map(Snapshot(customer: Reaction.Like, agent: Reaction.Heart, recalled: true)).Reactions);
        Assert.Empty(Map(Snapshot(customer: Reaction.Like, agent: Reaction.Heart, direction: MessageDirection.InternalNote)).Reactions);
    }

    private static ChatMessageItem Map(ChannelMessageSnapshot snapshot)
        => OmnichannelModelMapper.MapMessage(
            snapshot,
            new ConversationRoomItem
            {
                RoomId = snapshot.ConversationId,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = ChannelKind.ZaloPersonal,
                Title = "Khách",
            },
            Guid.NewGuid(),
            "Tôi",
            new Dictionary<Guid, string>());

    private static ChannelMessageSnapshot Snapshot(
        Reaction customer = Reaction.None,
        Reaction agent = Reaction.None,
        bool recalled = false,
        MessageDirection direction = MessageDirection.Inbound)
        => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            1,
            direction,
            Guid.Empty,
            Guid.Empty,
            "xin chào",
            Guid.Empty,
            string.Empty,
            string.Empty,
            0,
            DeliveryState.Sent,
            1_700_000_000_000,
            Guid.Empty,
            recalled,
            customer,
            agent);
}
