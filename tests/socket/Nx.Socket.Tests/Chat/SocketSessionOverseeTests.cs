// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Oversee;
using Nx.Contracts.Chat.Oversee.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Oversee;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Socket.Tests.Chat;

public sealed class SocketSessionOverseeTests
{
    [Theory]
    [InlineData(OpStatus.Forbidden)]
    [InlineData(OpStatus.NotFound)]
    [InlineData(OpStatus.Conflict)]
    [InlineData(OpStatus.Fault)]
    public void ReadOverseeRoomHistory_ForbiddenStatus_IsSurfacedWithoutRetry(OpStatus status)
    {
        Guid roomId = Guid.CreateVersion7();
        using ReadOverseeRoomHistoryReply reply = new()
        {
            Status = status,
            HasMore = true,
            Messages = [new MessageWire { RoomId = roomId, RoomSeq = 1, Body = "must not surface" }],
        };

        OverseeHistoryOutcome outcome = OverseeSocketClient.ToOverseeHistoryOutcome(reply);

        Assert.Equal(status, outcome.Status);
        Assert.False(outcome.IsOk);
        Assert.False(outcome.HasMore);
        Assert.Empty(outcome.Messages);

        using ListOverseeRoomsReply rooms = new()
        {
            Status = status,
            HasMore = true,
            Rooms = [new OverseeRoomWire { RoomId = roomId, Name = "x" }],
        };
        OverseeRoomsOutcome roomsOutcome = OverseeSocketClient.ToOverseeRoomsOutcome(rooms);
        Assert.Equal(status, roomsOutcome.Status);
        Assert.Empty(roomsOutcome.Rooms);

        // One request per call and no retry loop: the oversee client surface is exactly two single-shot methods.
        MethodInfo[] methods = [.. typeof(IOverseeSocketClient).GetMethods()];
        Assert.Equal(2, methods.Length);
    }

    [Fact]
    public void ReadOverseeRoomHistory_Ok_CopiesMessagesAndRooms()
    {
        Guid roomId = Guid.CreateVersion7();
        using ReadOverseeRoomHistoryReply history = new()
        {
            Status = OpStatus.Ok,
            HasMore = true,
            Messages = [new MessageWire { RoomId = roomId, RoomSeq = 7, Body = "hi" }],
        };
        OverseeHistoryOutcome outcome = OverseeSocketClient.ToOverseeHistoryOutcome(history);
        Assert.True(outcome.IsOk);
        Assert.True(outcome.HasMore);
        Assert.Equal(7, Assert.Single(outcome.Messages).RoomSeq);

        using ListOverseeRoomsReply rooms = new()
        {
            Status = OpStatus.Ok,
            Rooms = [new OverseeRoomWire { RoomId = roomId, Kind = RoomKind.PrivateChannel, Name = "ops", MemberCount = 3, IsDeleted = true }],
        };
        OverseeRoomSnapshot room = Assert.Single(OverseeSocketClient.ToOverseeRoomsOutcome(rooms).Rooms);
        Assert.Equal(roomId, room.RoomId);
        Assert.Equal("ops", room.Name);
        Assert.Equal((RoomKind.PrivateChannel, 3, true), (room.Kind, room.MemberCount, room.IsDeleted));
    }

    [Fact]
    public void OverseeCalls_NeverWriteLocalStore()
    {
        // Nx.Socket is a pure transport assembly: it must not reference any local persistence layer, so oversee results
        // can only ever live in caller memory (PDP Law 91/2025: no auditor-device accumulation of other people's chats).
        string[] referenced = [.. typeof(SocketSession).Assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        Assert.DoesNotContain(referenced, static n => n.Contains("Storage", StringComparison.OrdinalIgnoreCase) && n.StartsWith("Nx.UI", StringComparison.Ordinal));
        Assert.DoesNotContain(referenced, static n => n.Contains("Nalix.Database", StringComparison.OrdinalIgnoreCase));

        foreach (MethodInfo method in typeof(IOverseeSocketClient).GetMethods())
        {
            foreach (ParameterInfo parameter in method.GetParameters())
            {
                Assert.DoesNotContain("Storage", parameter.ParameterType.Name, StringComparison.Ordinal);
            }
        }
    }
}
