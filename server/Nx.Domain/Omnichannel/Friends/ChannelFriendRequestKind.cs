// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>Kind of a persisted friend lookup or friend request row.</summary>
public enum ChannelFriendRequestKind : byte
{
    /// <summary>Look up one user by phone.</summary>
    Lookup = 1,

    /// <summary>Send one friend request.</summary>
    Send = 2,

    /// <summary>Withdraw one sent friend request.</summary>
    Undo = 3,

    /// <summary>Accept one received friend request.</summary>
    Accept = 4,

    /// <summary>Decline one received friend request.</summary>
    Decline = 5,
}
