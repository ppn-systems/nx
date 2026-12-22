// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Channels;

/// <summary>
/// Client capability policy: whether the timeline of a conversation may load older provider history.
/// Reads the compiled capability table; the client never branches on a platform.
/// </summary>
public static class ChannelHistoryPagingPolicy
{
    /// <summary>Returns <see langword="true"/> for a writable channel conversation whose kind accepts history paging.</summary>
    public static bool Allows(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return room.ExternalChannel is ChannelKind kind
            && !room.IsOverseeReadOnly
            && ChannelCapabilitiesTable.For(kind).AcceptsHistoryPaging(room.IsGroup ? ChannelConversationKind.Group : ChannelConversationKind.Direct);
    }
}
