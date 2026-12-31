// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Oversee;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Handlers.Internal;
using Xunit;

namespace Nx.Host.Tests.Chat;

public sealed class ChatOverseeRoomWireMapperTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToWireOverseeRooms_SaysWhetherTheChannelWasDeleted(bool deleted)
    {
        OverseeRoomRecord record = new() { RoomId = RoomId.NewVersion7(), Kind = RoomKind.PublicChannel, IsDeleted = deleted };

        OverseeRoomWire wire = Assert.Single(ChatWireMapper.ToWireOverseeRooms([record]));

        Assert.Equal(deleted, wire.IsDeleted);
    }
}
