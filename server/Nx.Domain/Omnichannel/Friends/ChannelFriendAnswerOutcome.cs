// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>How the one provider call of an answer ended.</summary>
public enum ChannelFriendAnswerOutcome
{
    /// <summary>The provider carried the answer out.</summary>
    Succeeded,

    /// <summary>The provider refused with a code.</summary>
    Refused,

    /// <summary>The provider throttled or blocked the account.</summary>
    Blocked,

    /// <summary>Whether the provider carried it out is not known.</summary>
    Unknown,

    /// <summary>The provider was not asked.</summary>
    NotCalled,
}
