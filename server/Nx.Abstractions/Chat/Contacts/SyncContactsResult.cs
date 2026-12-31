// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Rooms;

namespace Nx.Abstractions.Chat.Contacts;

/// <summary>
/// Result of synchronizing a member's intra-organization contacts, friend requests,
/// group invitations, and stranger direct-messaging privacy preference.
/// </summary>
public sealed record SyncContactsResult
{
    /// <summary>Operation outcome status.</summary>
    public required OpStatus Status { get; init; }

    /// <summary>Whether non-friend colleagues may send direct messages to the caller.</summary>
    public bool AllowStrangerMessages { get; init; } = true;

    /// <summary>Accepted intra-organization friends.</summary>
    public IReadOnlyList<FriendContactRecord> Friends { get; init; } = [];

    /// <summary>Pending incoming friend requests.</summary>
    public IReadOnlyList<FriendRequestRecord> IncomingRequests { get; init; } = [];

    /// <summary>Pending outgoing friend requests.</summary>
    public IReadOnlyList<FriendRequestRecord> OutgoingRequests { get; init; } = [];

    /// <summary>Pending group or channel invitations.</summary>
    public IReadOnlyList<RoomInvitationRecord> RoomInvitations { get; init; } = [];
}
