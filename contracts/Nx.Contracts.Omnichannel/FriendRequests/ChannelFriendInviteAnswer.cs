// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.FriendRequests;

/// <summary>What an agent asks for a received friend request.</summary>
public enum ChannelFriendInviteAnswer : byte
{
    /// <summary>Accept the request.</summary>
    Accept = 1,

    /// <summary>Decline the request.</summary>
    Decline = 2,

    /// <summary>Close the card without asking the provider; only after an answer that left a note.</summary>
    Close = 3,
}
