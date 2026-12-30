// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Type of a labour contract; an annex has none.</summary>
public enum StaffContractType : byte
{
    /// <summary>Not given.</summary>
    NotGiven = 0,

    /// <summary>Indefinite term.</summary>
    Indefinite = 1,

    /// <summary>Fixed term.</summary>
    FixedTerm = 2,

    /// <summary>Probation.</summary>
    Probation = 3,

    /// <summary>Another type.</summary>
    Other = 4,
}
