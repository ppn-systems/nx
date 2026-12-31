// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Why no retention term is told although somebody has left.</summary>
public enum StaffReminderSilence : byte
{
    /// <summary>It is told, or nobody has left.</summary>
    None = 0,

    /// <summary>No retention term is set.</summary>
    NoTerm = 1,

    /// <summary>The organization is under a legal hold.</summary>
    LegalHold = 2,
}
