// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.Rooms.RoomSettings;

public sealed class RoomNotifyLevelLocalStoreTests
{
    [Fact]
    public void ConversationRoomItem_NotifyLevel_RoundTripsThroughLocalStoreJson()
    {
        ConversationRoomItem room = new()
        {
            RoomId = Guid.NewGuid(),
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "kenh",
            NotifyLevel = NotifyLevel.None,
        };

        string json = JsonSerializer.Serialize(room, LocalStoreJsonContext.Default.ConversationRoomItem);
        ConversationRoomItem? copy = JsonSerializer.Deserialize(json, LocalStoreJsonContext.Default.ConversationRoomItem);

        Assert.NotNull(copy);
        Assert.Equal(NotifyLevel.None, copy.NotifyLevel);
    }

    [Fact]
    public void ConversationRoomItem_LegacyJsonWithoutNotifyLevel_DeserializesAsDefault()
    {
        Guid id = Guid.NewGuid();
        string json = $$"""{"RoomId":"{{id}}","Section":0,"Kind":2,"Title":"cu"}""";

        ConversationRoomItem? room = JsonSerializer.Deserialize(json, LocalStoreJsonContext.Default.ConversationRoomItem);

        Assert.NotNull(room);
        Assert.Equal(NotifyLevel.Default, room.NotifyLevel);
    }
}
