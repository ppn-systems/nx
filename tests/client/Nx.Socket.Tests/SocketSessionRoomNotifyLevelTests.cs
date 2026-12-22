// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Socket.Chat;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionRoomNotifyLevelTests
{
    [Fact]
    public void SetRoomNotifyLevel_Populate_RoundTripsRoomIdAndLevel()
    {
        Guid roomId = Guid.CreateVersion7();
        using SetRoomNotifyLevel request = new();
        SocketSession.PopulateSetRoomNotifyLevel(request, roomId, NotifyLevel.None);
        using SetRoomNotifyLevel copy = SetRoomNotifyLevel.Deserialize(request.Serialize());

        Assert.Equal(ChatOpCode.SetRoomNotifyLevel, SetRoomNotifyLevel.StaticOpCode);
        Assert.Equal(roomId, copy.RoomId);
        Assert.Equal(NotifyLevel.None, copy.Level);
    }

    [Fact]
    public void CopyRoomSummary_CarriesNotifyLevelFromTheWire()
    {
        RoomSummaryWire wire = new() { RoomId = Guid.CreateVersion7(), NotifyLevel = NotifyLevel.Mentions };

        ChatRoomSummarySnapshot snapshot = SocketSession.CopyRoomSummary(wire);

        Assert.Equal(NotifyLevel.Mentions, snapshot.NotifyLevel);
    }
}
