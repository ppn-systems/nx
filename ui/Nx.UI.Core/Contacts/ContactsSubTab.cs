// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Contacts;

/// <summary>
/// Active category inside the Zalo-style Contacts (<c>Danh bạ</c>) workspace.
/// </summary>
public enum ContactsSubTab
{
    /// <summary>Alphabetical friends list.</summary>
    FriendsList = 0,

    /// <summary>Joined groups and channels.</summary>
    JoinedGroups = 1,

    /// <summary>Incoming and outgoing friend requests.</summary>
    FriendRequests = 2,

    /// <summary>Pending group and channel invitations.</summary>
    GroupInvitations = 3,
}
