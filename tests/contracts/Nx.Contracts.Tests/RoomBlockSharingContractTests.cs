// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Wire guards for <c>SetRoomBlockSharing</c> and <c>RoomSummaryWire.IsSharingBlocked</c>.</summary>
public sealed class RoomBlockSharingContractTests
{
    [Fact]
    public void SetRoomBlockSharing_OpCode_Is0x2092()
        => Assert.Equal((ushort)0x2092, SetRoomBlockSharing.StaticOpCode);

    [Fact]
    public void SetRoomBlockSharing_RoundTrips_RoomIdAndIsBlocked()
    {
        Guid roomId = Guid.Parse("01930000-0000-7000-8000-0000000000e1");
        using SetRoomBlockSharing packet = new() { RoomId = roomId, IsBlocked = true };
        using SetRoomBlockSharing copy = SetRoomBlockSharing.Deserialize(packet.Serialize());
        Assert.Equal(roomId, copy.RoomId);
        Assert.True(copy.IsBlocked);
    }

    [Fact]
    public void RoomSummaryWire_IsSharingBlocked_RoundTrips()
    {
        using SyncRoomsReply reply = new()
        {
            Rooms = [new RoomSummaryWire { RoomId = Guid.NewGuid(), IsSharingBlocked = true }],
        };
        using SyncRoomsReply copy = SyncRoomsReply.Deserialize(reply.Serialize());
        Assert.True(Assert.Single(copy.Rooms).IsSharingBlocked);
    }
}
