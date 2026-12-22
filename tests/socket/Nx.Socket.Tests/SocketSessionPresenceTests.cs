// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Common;
using Nx.Socket.Chat;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionPresenceTests
{
    [Fact]
    public void SetTypingAsync_SendsSetTypingAndMapsStatus()
    {
        Guid roomId = Guid.CreateVersion7();
        Assert.Equal(ChatOpCode.SetTyping, SetTyping.StaticOpCode);

        using SetTyping request = new();
        ChatMessageSocketClient.PopulateSetTyping(request, roomId, true);
        using SetTyping copy = SetTyping.Deserialize(request.Serialize());
        Assert.Equal(roomId, copy.RoomId);
        Assert.True(copy.IsTyping);

        using MutationResult reply = new() { Status = OpStatus.Forbidden };
        using MutationResult replyCopy = MutationResult.Deserialize(reply.Serialize());
        Assert.Equal(OpStatus.Forbidden, replyCopy.Status);
    }

    [Fact]
    public void GetRoomReadStatesAsync_CopiesParallelArraysOutOfPooledReply()
    {
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        RoomReadStatesOutcome outcome;
        using (GetRoomReadStatesReply reply = new()
        {
            Status = OpStatus.Ok,
            RoomId = Guid.CreateVersion7(),
            ReceiptsEnabled = true,
            IsAggregate = false,
            MemberIds = [a, b],
            ReadSeqs = [3L, 8L],
        })
        {
            outcome = ChatMessageSocketClient.ToReadStatesOutcome(reply);
            reply.MemberIds[0] = Guid.Empty;
            reply.ReadSeqs[0] = -1;
        }

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.True(outcome.ReceiptsEnabled);
        Assert.False(outcome.IsAggregate);
        Assert.Equal([a, b], outcome.MemberIds);
        Assert.Equal([3L, 8L], outcome.ReadSeqs);
    }

    [Fact]
    public void SubscribeRoomTyping_DeliversPushSnapshot()
    {
        Guid roomId = Guid.CreateVersion7();
        Guid memberId = Guid.CreateVersion7();
        using RoomTypingEvent packet = new() { RoomId = roomId, MemberId = memberId, IsTyping = true };

        RoomTypingPush push = ChatMessageSocketClient.ToTypingPush(packet);

        Assert.Equal(new RoomTypingPush(roomId, memberId, true), push);
    }

    [Fact]
    public void SubscribeRoomReadReceipts_DeliversPushSnapshot()
    {
        Guid roomId = Guid.CreateVersion7();
        Guid memberId = Guid.CreateVersion7();
        using RoomReadReceiptEvent packet = new() { RoomId = roomId, MemberId = memberId, LastReadSeq = 12 };

        RoomReadReceiptPush push = ChatMessageSocketClient.ToReadReceiptPush(packet);

        Assert.Equal(new RoomReadReceiptPush(roomId, memberId, 12), push);
    }
}
