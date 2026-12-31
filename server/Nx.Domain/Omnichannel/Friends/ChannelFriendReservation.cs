// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>Outcome of atomically reserving a friend lookup or friend request against the account limits.</summary>
public enum ChannelFriendReservation
{
    /// <summary>The row was inserted; the command may be queued.</summary>
    Reserved,

    /// <summary>The account reached its daily limit.</summary>
    DailyCapReached,

    /// <summary>A request to the same contact was sent within the cooldown.</summary>
    CooldownActive,

    /// <summary>The channel account does not exist in the organization.</summary>
    AccountNotFound,

    /// <summary>The request to withdraw is not a sent request of this channel account, or an undo for it is already in flight.</summary>
    TargetNotUndoable,
}
