// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>Kind of a persisted friend lookup or friend request row.</summary>
public enum ChannelFriendRequestKind : byte
{
    /// <summary>Look up one user by phone.</summary>
    Lookup = 1,

    /// <summary>Send one friend request.</summary>
    Send = 2,

    /// <summary>Withdraw one sent friend request.</summary>
    Undo = 3,
}
