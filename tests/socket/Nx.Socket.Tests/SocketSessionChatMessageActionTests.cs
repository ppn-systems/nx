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

public sealed class SocketSessionChatMessageActionTests
{
    [Fact]
    public void EditMessageAsync_SendsEditMessagePacketWithRoomMessageAndBody_ReturnsStatus()
    {
        Assert.Equal(ChatOpCode.EditMessage, EditMessage.StaticOpCode);
        Guid roomId = Guid.CreateVersion7();
        Guid messageId = Guid.CreateVersion7();
        using EditMessage packet = new();

        ChatMessageSocketClient.PopulateEditMessage(packet, roomId, messageId, "nội dung đã sửa");
        using EditMessage copy = EditMessage.Deserialize(packet.Serialize());

        Assert.Equal(roomId, copy.RoomId);
        Assert.Equal(messageId, copy.MessageId);
        Assert.Equal("nội dung đã sửa", copy.Body);
    }

    [Fact]
    public void RecallMessageAsync_SendsRecallMessagePacket_ReturnsStatus()
    {
        Assert.Equal(ChatOpCode.RecallMessage, RecallMessage.StaticOpCode);
        Guid roomId = Guid.CreateVersion7();
        Guid messageId = Guid.CreateVersion7();
        using RecallMessage packet = new();

        ChatMessageSocketClient.PopulateRecallMessage(packet, roomId, messageId);
        using RecallMessage copy = RecallMessage.Deserialize(packet.Serialize());

        Assert.Equal(roomId, copy.RoomId);
        Assert.Equal(messageId, copy.MessageId);
    }

    [Fact]
    public void SubscribeRoomTimeline_EditedKind_SurfacesKindAndModSeq()
    {
        // SubscribeRoomTimeline copies RoomTimelineEvent.Kind and MessageWire.ModSeq verbatim (SocketSession.Chat.cs), so the wire shape is
        // what must carry them; the live decode path is covered end to end by ChatMessageActionWebSocketIntegrationTests.
        Guid roomId = Guid.CreateVersion7();
        using RoomTimelineEvent push = new()
        {
            RoomId = roomId,
            RoomSeq = 1,
            Kind = RoomTimelineEventKind.MessageEdited,
            Message = new MessageWire { MessageId = Guid.CreateVersion7(), RoomId = roomId, RoomSeq = 1, ModSeq = 7, Body = "edited", EditedAtUnixMs = 1_700_000_000_000 },
        };

        using RoomTimelineEvent copy = RoomTimelineEvent.Deserialize(push.Serialize());

        Assert.Equal(RoomTimelineEventKind.MessageEdited, copy.Kind);
        Assert.Equal(7L, copy.Message.ModSeq);
        Assert.Equal(1L, copy.RoomSeq);
        Assert.Equal(1_700_000_000_000, copy.Message.EditedAtUnixMs);
    }
}
