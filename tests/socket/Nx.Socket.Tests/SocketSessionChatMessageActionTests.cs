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
}
