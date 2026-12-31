// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>What a reminder of a staff record is about.</summary>
public enum StaffReminderKind : byte
{
    /// <summary>Not given; in a list request, every kind.</summary>
    NotGiven = 0,

    /// <summary>The contract that counts expires.</summary>
    Contract = 1,

    /// <summary>The ID card or passport expires.</summary>
    Paper = 2,

    /// <summary>The retention term is over.</summary>
    Retention = 3,
}
