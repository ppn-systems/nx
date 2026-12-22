// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Messages;

/// <summary>
/// Emoji reaction on a message.
/// </summary>
public enum Reaction : byte
{
    /// <summary>No reaction.</summary>
    None = 0,
    /// <summary>Like.</summary>
    Like = 1,
    /// <summary>Heart.</summary>
    Heart = 2,
    /// <summary>Haha.</summary>
    Haha = 3,
    /// <summary>Wow.</summary>
    Wow = 4,
    /// <summary>Cry.</summary>
    Cry = 5,
    /// <summary>Angry.</summary>
    Angry = 6,
}
