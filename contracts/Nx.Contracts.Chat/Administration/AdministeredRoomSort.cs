// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Administration;

/// <summary>What the numbered pages of the channels are ordered by.</summary>
public enum AdministeredRoomSort : byte
{
    /// <summary>The name, without accents or case.</summary>
    Name = 0,

    /// <summary>The number of members.</summary>
    Members = 1,

    /// <summary>The time of the last member message.</summary>
    LastActivity = 2,
}
