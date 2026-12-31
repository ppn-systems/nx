// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>Which side did what a friend event tells.</summary>
public enum ChannelFriendActor : byte
{
    /// <summary>The provider did not say.</summary>
    Unknown = 0,

    /// <summary>The other person.</summary>
    Person = 1,

    /// <summary>The connected account itself.</summary>
    Account = 2,
}
