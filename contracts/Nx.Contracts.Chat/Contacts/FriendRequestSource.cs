// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Contacts;

/// <summary>
/// Wire representation of where a friend request was initiated.
/// </summary>
public enum FriendRequestSource : byte
{
    /// <summary>Source not provided or not recognized.</summary>
    Unknown = 0,

    /// <summary>Initiated from the organization directory.</summary>
    Directory = 1,

    /// <summary>Initiated from a chat conversation.</summary>
    Chat = 2,

    /// <summary>Initiated from a member profile.</summary>
    Profile = 3,
}
