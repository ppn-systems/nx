// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Oversee;
using Nx.Contracts.Chat.Oversee.C2S;
using Nx.Contracts.Chat.Oversee.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class ChatOverseeContractTests
{
    [Fact]
    public void ListOverseeRooms_OpCode_Is0x2070()
        => Assert.Equal((ushort)0x2070, ListOverseeRooms.StaticOpCode);

    [Fact]
    public void ReadOverseeRoomHistory_OpCode_Is0x2072()
        => Assert.Equal((ushort)0x2072, ReadOverseeRoomHistory.StaticOpCode);

    [Fact]
    public void OverseeReplies_OpCodes_AreOddSuccessors()
    {
        Assert.Equal((ushort)(ListOverseeRooms.StaticOpCode + 1), ListOverseeRoomsReply.StaticOpCode);
        Assert.Equal((ushort)(ReadOverseeRoomHistory.StaticOpCode + 1), ReadOverseeRoomHistoryReply.StaticOpCode);
        Assert.Equal(1, ListOverseeRoomsReply.StaticOpCode % 2);
        Assert.Equal(1, ReadOverseeRoomHistoryReply.StaticOpCode % 2);
    }

    [Fact]
    public void AuditAction_OverseeValues_AreUniqueAndAfterChannelAccountTokenUpdated()
    {
        byte listed = (byte)AuditAction.ChatOverseeRoomsListed;
        byte read = (byte)AuditAction.ChatOverseeRoomRead;
        byte floor = (byte)AuditAction.ChannelAccountTokenUpdated;

        Assert.NotEqual(listed, read);
        Assert.True(listed > floor);
        Assert.True(read > floor);

        foreach (AuditAction other in Enum.GetValues<AuditAction>()
                     .Where(static a => a is not AuditAction.ChatOverseeRoomsListed and not AuditAction.ChatOverseeRoomRead))
        {
            Assert.NotEqual(listed, (byte)other);
            Assert.NotEqual(read, (byte)other);
        }

        Assert.Equal(1, Enum.GetValues<AuditTargetKind>().Count(static k => k == AuditTargetKind.Room));
    }

    [Fact]
    public void OverseeReplies_RoundTrip_PreserveFields()
    {
        Guid roomId = Guid.NewGuid();

        using ListOverseeRoomsReply listReply = new()
        {
            Status = OpStatus.Ok,
            HasMore = true,
            Rooms =
            [
                new OverseeRoomWire
                {
                    RoomId = roomId,
                    Kind = RoomKind.PrivateChannel,
                    Name = "ops",
                    Topic = "t",
                    LastSeq = 9,
                    MemberCount = 4,
                    IsArchived = true,
                },
            ],
        };

        using ListOverseeRoomsReply listCopy = ListOverseeRoomsReply.Deserialize(listReply.Serialize());
        Assert.Equal(OpStatus.Ok, listCopy.Status);
        Assert.True(listCopy.HasMore);
        OverseeRoomWire room = Assert.Single(listCopy.Rooms);
        Assert.Equal(roomId, room.RoomId);
        Assert.Equal(RoomKind.PrivateChannel, room.Kind);
        Assert.Equal("ops", room.Name);
        Assert.Equal(9, room.LastSeq);
        Assert.Equal(4, room.MemberCount);
        Assert.True(room.IsArchived);

        using ReadOverseeRoomHistoryReply historyReply = new()
        {
            Status = OpStatus.Ok,
            RoomId = roomId,
            HasMore = true,
            Messages = [new MessageWire { RoomId = roomId, RoomSeq = 3, Body = "hello" }],
        };

        using ReadOverseeRoomHistoryReply historyCopy = ReadOverseeRoomHistoryReply.Deserialize(historyReply.Serialize());
        Assert.Equal(roomId, historyCopy.RoomId);
        Assert.True(historyCopy.HasMore);
        MessageWire message = Assert.Single(historyCopy.Messages);
        Assert.Equal(3, message.RoomSeq);
        Assert.Equal("hello", message.Body);
    }
}
