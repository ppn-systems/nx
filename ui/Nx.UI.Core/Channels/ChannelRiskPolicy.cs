// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Channels;

/// <summary>
/// Client capability policy: whether a conversation must carry the permanent account-risk badge.
/// Reads the compiled capability table; the client never branches on a platform.
/// </summary>
public static class ChannelRiskPolicy
{
    /// <summary>Returns <see langword="true"/> for a conversation of a platform connected without an official interface.</summary>
    public static bool ShowsUnofficialBadge(ConversationRoomItem? room)
        => room?.ExternalChannel is ChannelKind kind && ChannelCapabilitiesTable.For(kind).UnofficialInterface;
}
