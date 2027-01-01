// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

[Collection("Headless")]
public sealed class OmnichannelSupportStatusRemovedTests
{
    [Fact]
    public void LegacyCachedRoomPayload_WithOmniState_StillDeserializes()
    {
        Guid roomId = Guid.NewGuid();
        string json = JsonSerializer.Serialize(new ConversationRoomItem { RoomId = roomId, Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.ExternalCustomer, Title = "Khách cũ", CustomerHandle = "0901234567" }, LocalStoreJsonContext.Default.ConversationRoomItem);
        json = json.TrimEnd('}') + ",\"OmniState\":2}";

        ConversationRoomItem? room = JsonSerializer.Deserialize(json, LocalStoreJsonContext.Default.ConversationRoomItem);

        Assert.NotNull(room);
        Assert.Equal(roomId, room.RoomId);
        Assert.Equal("Khách cũ", room.Title);
        Assert.Equal(string.Empty, room.CustomerHandle); // No store holds a phone number.
    }
}
