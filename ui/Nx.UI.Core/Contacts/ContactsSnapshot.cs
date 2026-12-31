// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Core.Contacts;

/// <summary>
/// Complete snapshot of a member's intra-organization contacts, friend requests,
/// group invitations, and stranger direct-messaging privacy preference.
/// </summary>
public sealed record ContactsSnapshot
{
    /// <summary>What a read that was not answered gives: it says nothing about the member's contacts.</summary>
    public static ContactsSnapshot Empty { get; } = new() { IsAnswered = false };

    /// <summary>False when the server refused the read; an answered one may still list nobody.</summary>
    public bool IsAnswered { get; init; } = true;

    /// <summary>Whether non-friend colleagues may send 1-1 direct messages to the caller.</summary>
    public bool AllowStrangerMessages { get; init; } = true;

    /// <summary>Accepted intra-organization friends.</summary>
    public IReadOnlyList<FriendContactItem> Friends { get; init; } = [];

    /// <summary>Pending incoming friend requests.</summary>
    public IReadOnlyList<FriendRequestItem> IncomingRequests { get; init; } = [];

    /// <summary>Pending outgoing friend requests.</summary>
    public IReadOnlyList<FriendRequestItem> OutgoingRequests { get; init; } = [];

    /// <summary>Pending group or channel invitations.</summary>
    public IReadOnlyList<RoomInvitationItem> RoomInvitations { get; init; } = [];
}
