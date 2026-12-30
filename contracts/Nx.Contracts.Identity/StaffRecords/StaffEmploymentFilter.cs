// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Whether the list holds people who work, who left, or both.</summary>
public enum StaffEmploymentFilter : byte
{
    /// <summary>Everybody.</summary>
    All = 0,

    /// <summary>No leaving date, or a later one.</summary>
    Working = 1,

    /// <summary>The leaving date is today or earlier.</summary>
    Left = 2,
}
