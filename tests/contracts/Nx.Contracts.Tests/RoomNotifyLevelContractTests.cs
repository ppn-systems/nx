// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Wire guards for <c>SetRoomNotifyLevel</c> and <c>RoomSummaryWire.NotifyLevel</c>.</summary>
public sealed class RoomNotifyLevelContractTests
{
    [Fact]
    public void SetRoomNotifyLevel_OpCode_Is0x2090()
        => Assert.Equal((ushort)0x2090, SetRoomNotifyLevel.StaticOpCode);

    [Fact]
    public void SetRoomNotifyLevel_RoundTrips_RoomIdAndLevel()
    {
        Guid roomId = Guid.Parse("01930000-0000-7000-8000-0000000000d1");
        using SetRoomNotifyLevel packet = new() { RoomId = roomId, Level = NotifyLevel.Mentions };
        using SetRoomNotifyLevel copy = SetRoomNotifyLevel.Deserialize(packet.Serialize());
        Assert.Equal(roomId, copy.RoomId);
        Assert.Equal(NotifyLevel.Mentions, copy.Level);
    }

    [Fact]
    public void NotifyLevel_Values_AreDefault0All1Mentions2None3()
    {
        Assert.Equal((byte)0, (byte)NotifyLevel.Default);
        Assert.Equal((byte)1, (byte)NotifyLevel.All);
        Assert.Equal((byte)2, (byte)NotifyLevel.Mentions);
        Assert.Equal((byte)3, (byte)NotifyLevel.None);
    }

    [Fact]
    public void NotifyLevel_UnderlyingType_IsByte()
        => Assert.Equal(typeof(byte), Enum.GetUnderlyingType(typeof(NotifyLevel)));

    [Fact]
    public void RoomSummaryWire_NotifyLevel_RoundTripsAtOrder24()
    {
        using SyncRoomsReply reply = new()
        {
            Rooms = [new RoomSummaryWire { RoomId = Guid.NewGuid(), NotifyLevel = NotifyLevel.None, PinnedMessagePreview = "p" }],
        };
        using SyncRoomsReply copy = SyncRoomsReply.Deserialize(reply.Serialize());
        Assert.Equal(NotifyLevel.None, Assert.Single(copy.Rooms).NotifyLevel);
        Assert.Equal("p", copy.Rooms[0].PinnedMessagePreview);
    }

    [Fact]
    public void RoomSummaryWire_NotifyLevel_DefaultsToDefault()
    {
        RoomSummaryWire wire = new();
        Assert.Equal(NotifyLevel.Default, wire.NotifyLevel);
    }
}
