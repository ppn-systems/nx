// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>What a save does with a protected value.</summary>
public enum StaffValueAction : byte
{
    /// <summary>Leave the stored value as it is.</summary>
    Keep = 0,

    /// <summary>Store the value sent.</summary>
    Set = 1,

    /// <summary>Remove the stored value.</summary>
    Clear = 2,
}
