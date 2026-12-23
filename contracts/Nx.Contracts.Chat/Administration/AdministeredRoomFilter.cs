// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Contracts.Chat.Administration;

/// <summary>Conditions that narrow a list of channels for administration.</summary>
[Flags]
public enum AdministeredRoomFilter : byte
{
    /// <summary>No further condition.</summary>
    None = 0,

    /// <summary>No owner with an active account.</summary>
    WithoutOwner = 1,

    /// <summary>No member message for 90 days.</summary>
    Inactive = 2,

    /// <summary>Closed.</summary>
    Closed = 4,
}
