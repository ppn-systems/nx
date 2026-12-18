// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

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
