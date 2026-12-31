// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.FriendRequests;

/// <summary>What happened to the last answer of a friend request that is waiting again.</summary>
public enum ChannelFriendInviteNote : byte
{
    /// <summary>Nothing to say.</summary>
    None = 0,

    /// <summary>The provider may or may not have carried out the answer.</summary>
    OutcomeUnknown = 1,

    /// <summary>The provider refused the answer.</summary>
    Refused = 2,
}
