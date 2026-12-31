// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>Whether an answer may be sent to the provider now.</summary>
public enum ChannelFriendAnswerStart
{
    /// <summary>It is marked as being sent: send it.</summary>
    Marked,

    /// <summary>It was marked before, so it may have been sent already.</summary>
    AlreadyStarted,

    /// <summary>The card no longer names it.</summary>
    Superseded,
}
