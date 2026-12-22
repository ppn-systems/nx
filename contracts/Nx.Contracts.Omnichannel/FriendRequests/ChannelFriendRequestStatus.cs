// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.FriendRequests;

/// <summary>
/// Progress or outcome of one friend lookup or friend request on a channel account.
/// </summary>
public enum ChannelFriendRequestStatus : byte
{
    /// <summary>Queued for the connector; no provider answer yet.</summary>
    Pending = 1,

    /// <summary>The lookup found one user.</summary>
    Found = 2,

    /// <summary>The lookup found no visible user (absent and hidden are not distinguished).</summary>
    NotFound = 3,

    /// <summary>The friend request was sent.</summary>
    Sent = 4,

    /// <summary>The attempt failed; see the error code.</summary>
    Failed = 5,

    /// <summary>The provider throttled or blocked the account; the account is paused for a while.</summary>
    Blocked = 6,

    /// <summary>The friend request was withdrawn (on the original send row, and on the undo row that withdrew it).</summary>
    Withdrawn = 7,
}
