// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Contacts;

/// <summary>
/// Kind of real-time change delivered in <c>ContactsChangedEvent</c>.
/// </summary>
public enum ContactsChangeKind : byte
{
    /// <summary>General contacts snapshot refresh required.</summary>
    SnapshotChanged = 0,

    /// <summary>A colleague sent the member a new friend request.</summary>
    FriendRequestReceived = 1,

    /// <summary>A pending friend request was accepted.</summary>
    FriendRequestAccepted = 2,

    /// <summary>A pending friend request was rejected or cancelled.</summary>
    FriendRequestUpdated = 3,

    /// <summary>An existing friendship was removed.</summary>
    FriendRemoved = 4,

    /// <summary>A colleague invited the member to a group or channel.</summary>
    RoomInvitationReceived = 5,

    /// <summary>A pending group or channel invitation was accepted or declined.</summary>
    RoomInvitationUpdated = 6,

    /// <summary>The member's stranger-messaging privacy setting changed.</summary>
    PrivacyUpdated = 7,
}
