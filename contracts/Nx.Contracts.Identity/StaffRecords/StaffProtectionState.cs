// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Whether protected values can be set and opened.</summary>
public enum StaffProtectionState : byte
{
    /// <summary>Not said.</summary>
    Unknown = 0,

    /// <summary>They can.</summary>
    Available = 1,

    /// <summary>The server has no key.</summary>
    NoKey = 2,

    /// <summary>The server's key does not open what this organization stored.</summary>
    WrongKey = 3,
}
