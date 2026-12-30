// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Kind of the identity paper of a staff record.</summary>
public enum StaffPaperKind : byte
{
    /// <summary>Not entered.</summary>
    NotGiven = 0,

    /// <summary>Identity card.</summary>
    IdCard = 1,

    /// <summary>Passport.</summary>
    Passport = 2,
}
