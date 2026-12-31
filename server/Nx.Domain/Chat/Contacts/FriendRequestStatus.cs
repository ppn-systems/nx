// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Chat.Contacts;

/// <summary>
/// Lifecycle status for friend requests.
/// </summary>
public enum FriendRequestStatus : short
{
    /// <summary>Awaiting recipient decision.</summary>
    Pending = 1,

    /// <summary>Accepted by the recipient.</summary>
    Accepted = 2,

    /// <summary>Declined by the recipient.</summary>
    Rejected = 3,

    /// <summary>Cancelled by the sender.</summary>
    Cancelled = 4,
}
