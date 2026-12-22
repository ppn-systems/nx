// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages.C2S;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class ChatSearchContractTests
{
    [Fact]
    public void SearchRoomMessages_CursorFields_DefaultToNone()
    {
        using SearchRoomMessages packet = new();

        Assert.Equal(0L, packet.BeforeUnixMs);
        Assert.Equal(Guid.Empty, packet.BeforeMessageId);
    }

    [Fact]
    public void SearchRoomMessages_CursorFields_RoundTripThroughFormatter()
    {
        Guid cursorId = Guid.CreateVersion7();
        using SearchRoomMessages packet = new()
        {
            RoomId = Guid.Empty,
            Query = "nguy",
            Limit = 30,
            BeforeUnixMs = 1_700_000_000_123L,
            BeforeMessageId = cursorId,
        };

        using SearchRoomMessages copy = SearchRoomMessages.Deserialize(packet.Serialize());

        Assert.Equal(Guid.Empty, copy.RoomId);
        Assert.Equal("nguy", copy.Query);
        Assert.Equal(30, copy.Limit);
        Assert.Equal(1_700_000_000_123L, copy.BeforeUnixMs);
        Assert.Equal(cursorId, copy.BeforeMessageId);
    }
}
