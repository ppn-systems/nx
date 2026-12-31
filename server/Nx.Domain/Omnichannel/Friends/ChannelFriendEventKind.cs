// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>What a provider told about a friend request or a friendship.</summary>
public enum ChannelFriendEventKind : byte
{
    /// <summary>A friend request was made.</summary>
    Requested = 1,

    /// <summary>A friend request was withdrawn by the one who made it.</summary>
    Withdrawn = 2,

    /// <summary>A friend request was rejected.</summary>
    Rejected = 3,

    /// <summary>The two became friends.</summary>
    Added = 4,

    /// <summary>The two are no longer friends.</summary>
    Removed = 5,
}
