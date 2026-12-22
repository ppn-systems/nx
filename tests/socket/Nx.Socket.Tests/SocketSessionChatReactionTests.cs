// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Socket.Chat;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionChatReactionTests
{
    private const string Like = "\U0001F44D";

    [Fact]
    public void SetReactionAsync_SendsSetReactionPacketWithRoomMessageAndEmoji_ReturnsStatus()
    {
        Assert.Equal(ChatOpCode.SetReaction, SetReaction.StaticOpCode);
        Guid roomId = Guid.CreateVersion7();
        Guid messageId = Guid.CreateVersion7();
        using SetReaction packet = new();

        ChatMessageSocketClient.PopulateSetReaction(packet, roomId, messageId, Like);
        using SetReaction copy = SetReaction.Deserialize(packet.Serialize());

        Assert.Equal(roomId, copy.RoomId);
        Assert.Equal(messageId, copy.MessageId);
        Assert.Equal(Like, copy.Emoji);
    }

    [Fact]
    public void RemoveReactionAsync_SendsRemoveReactionPacket_ReturnsStatus()
    {
        Assert.Equal(ChatOpCode.RemoveReaction, RemoveReaction.StaticOpCode);
        Guid roomId = Guid.CreateVersion7();
        Guid messageId = Guid.CreateVersion7();
        using RemoveReaction packet = new();

        ChatMessageSocketClient.PopulateRemoveReaction(packet, roomId, messageId);
        using RemoveReaction copy = RemoveReaction.Deserialize(packet.Serialize());

        Assert.Equal(roomId, copy.RoomId);
        Assert.Equal(messageId, copy.MessageId);
    }

    [Fact]
    public void SubscribeRoomTimeline_ReactionsChangedKind_SurfacesKindModSeqAndReactions()
    {
        Guid roomId = Guid.CreateVersion7();
        Guid reactor = Guid.CreateVersion7();
        using RoomTimelineEvent push = new()
        {
            RoomId = roomId,
            RoomSeq = 1,
            Kind = RoomTimelineEventKind.MessageReactionsChanged,
            Message = new MessageWire
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = roomId,
                RoomSeq = 1,
                ModSeq = 9,
                Reactions = [new ReactionWire { Emoji = Like, Count = 1, ReactedByMe = false, ReactorIds = [reactor] }],
            },
        };

        using RoomTimelineEvent copy = RoomTimelineEvent.Deserialize(push.Serialize());
        ChatMessageSnapshot snapshot = ChatMessageMapper.CopyMessage(copy.Message);

        Assert.Equal(RoomTimelineEventKind.MessageReactionsChanged, copy.Kind);
        Assert.Equal(9L, snapshot.ModSeq);
        ChatReactionSnapshot chip = Assert.Single(snapshot.Reactions!);
        Assert.Equal(Like, chip.Emoji);
        Assert.Equal(1, chip.Count);
        Assert.False(chip.ReactedByMe);
        Assert.Equal([reactor], chip.ReactorIds);
    }

    [Fact]
    public void CopyMessage_ReactionArraysAreClonedOutOfThePooledPacket()
    {
        Guid reactor = Guid.CreateVersion7();
        Guid[] wireReactors = [reactor];
        MessageWire wire = new()
        {
            MessageId = Guid.CreateVersion7(),
            Reactions = [new ReactionWire { Emoji = Like, Count = 1, ReactorIds = wireReactors }],
        };

        ChatMessageSnapshot snapshot = ChatMessageMapper.CopyMessage(wire);
        wireReactors[0] = Guid.Empty;
        wire.Reactions[0].Emoji = "mutated";

        ChatReactionSnapshot chip = Assert.Single(snapshot.Reactions!);
        Assert.Equal(Like, chip.Emoji);
        Assert.Equal([reactor], chip.ReactorIds);
        Assert.Empty(ChatMessageMapper.CopyMessage(new MessageWire()).Reactions!);
    }
}
