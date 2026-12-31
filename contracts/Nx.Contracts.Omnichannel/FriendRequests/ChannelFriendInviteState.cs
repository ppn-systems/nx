// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.FriendRequests;

/// <summary>State of a friend request a channel account received.</summary>
public enum ChannelFriendInviteState : byte
{
    /// <summary>Waiting for an agent to answer.</summary>
    Waiting = 1,

    /// <summary>An accept is on its way to the provider.</summary>
    Accepting = 2,

    /// <summary>A decline is on its way to the provider.</summary>
    Declining = 3,

    /// <summary>The request was accepted.</summary>
    Accepted = 4,

    /// <summary>The request was declined.</summary>
    Declined = 5,

    /// <summary>The request can no longer be answered.</summary>
    NoLongerOpen = 6,
}
