// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>What a file of a staff record is.</summary>
public enum StaffFileKind : byte
{
    /// <summary>Not given; refused.</summary>
    NotGiven = 0,

    /// <summary>Employment contract or annex.</summary>
    Contract = 1,

    /// <summary>Front of the ID card.</summary>
    IdCardFront = 2,

    /// <summary>Back of the ID card.</summary>
    IdCardBack = 3,

    /// <summary>Degree or certificate.</summary>
    Degree = 4,

    /// <summary>CV.</summary>
    Cv = 5,

    /// <summary>Decision.</summary>
    Decision = 6,

    /// <summary>Health certificate.</summary>
    HealthCertificate = 7,

    /// <summary>Anything else.</summary>
    Other = 8,
}
