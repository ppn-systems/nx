// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Kind of a repeated row of a staff record.</summary>
public enum StaffRowKind : byte
{
    /// <summary>Not given.</summary>
    NotGiven = 0,

    /// <summary>Contract or annex.</summary>
    Contract = 1,

    /// <summary>Pay.</summary>
    Pay = 2,

    /// <summary>Event.</summary>
    Event = 3,

    /// <summary>Days off and overtime of a year.</summary>
    Year = 4,
}
