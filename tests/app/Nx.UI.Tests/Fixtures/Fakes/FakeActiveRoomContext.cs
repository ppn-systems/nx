// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.Tests.Fixtures.Fakes;

internal sealed class FakeActiveRoomContext : IActiveRoomContext
{
    public Guid ActiveRoomId { get; set; }

    public ConversationRoomItem? ActiveRoom { get; set; }

    public bool IsOmnichannelRoom { get; set; }

    /// <summary>Listed rooms that are not on screen.</summary>
    public Dictionary<Guid, ConversationRoomItem> Others { get; } = [];

    /// <summary>The listed room with this id, as a host's cache finds it.</summary>
    public ConversationRoomItem? Find(Guid roomId)
        => this.ActiveRoom?.RoomId == roomId ? this.ActiveRoom : this.Others.GetValueOrDefault(roomId);
}
