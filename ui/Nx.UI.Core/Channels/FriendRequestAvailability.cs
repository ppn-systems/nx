// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.FriendRequests.C2S;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Channels;

/// <summary>
/// Decides whether the friend request entry is offered for a conversation. The gate only hides the entry; the server
/// re-checks every rule. The platform is read through the capability table, never by comparing the channel kind.
/// </summary>
public static class FriendRequestAvailability
{
    /// <summary>Greeting limit; mirror of <c>ChannelFriendRequestPolicy.MaxGreetingChars</c> (server).</summary>
    public const int MaxGreetingChars = 120;

    /// <summary>Phone input limit; the wire bound of the lookup packet.</summary>
    public const int MaxPhoneChars = FindChannelFriendByPhone.MaxPhone;

    /// <summary>Returns whether the entry is offered for <paramref name="room"/>.</summary>
    public static bool CanOffer(ConversationRoomItem? room, OmnichannelPermissionSet permissions, bool hasClient)
    {
        System.ArgumentNullException.ThrowIfNull(permissions);
        if (!hasClient || room is null || room.ChannelAccountId == System.Guid.Empty || !permissions.CanSendFriendRequests)
        {
            return false;
        }

        return room.ExternalChannel is ChannelKind kind && ChannelCapabilitiesTable.For(kind).FriendRequests;
    }

    /// <summary>
    /// Returns the channel accounts a request can be started from without a conversation: those of the customer
    /// conversations in <paramref name="rooms"/> that offer the entry, each once, the oldest account first.
    /// </summary>
    public static IReadOnlyList<System.Guid> Accounts(IReadOnlyList<ConversationRoomItem> rooms, OmnichannelPermissionSet permissions, bool hasClient)
    {
        System.ArgumentNullException.ThrowIfNull(rooms);
        System.ArgumentNullException.ThrowIfNull(permissions);
        return
        [
            .. rooms.Where(room => room.Section == WorkspaceSection.Omnichannel && CanOffer(room, permissions, hasClient))
                .Select(static room => room.ChannelAccountId)
                .Distinct()
                .Order(),
        ];
    }
}
