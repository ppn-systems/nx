// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Kind of an event in a staff record.</summary>
public enum StaffEventKind : byte
{
    /// <summary>Not given.</summary>
    NotGiven = 0,

    /// <summary>Training.</summary>
    Training = 1,

    /// <summary>Discipline.</summary>
    Discipline = 2,

    /// <summary>Accident.</summary>
    Accident = 3,

    /// <summary>Occupational disease.</summary>
    OccupationalDisease = 4,
}
