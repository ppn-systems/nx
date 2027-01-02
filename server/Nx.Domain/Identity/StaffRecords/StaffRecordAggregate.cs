// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Domain.Identity.StaffRecords;

/// <summary>A record with its rows and what decisions about it need.</summary>
public sealed record StaffRecordAggregate
{
    /// <summary>The record.</summary>
    public required StaffRecord Record { get; init; }

    /// <summary>Required fields the record lacks; filled where one record is read to be shown.</summary>
    public StaffMissingFields Missing { get; init; }

    /// <summary>Contracts and annexes.</summary>
    public IReadOnlyList<StaffContractRow> Contracts { get; init; } = [];

    /// <summary>Pay rows.</summary>
    public IReadOnlyList<StaffPayRowRecord> Pay { get; init; } = [];

    /// <summary>Events.</summary>
    public IReadOnlyList<StaffEventRow> Events { get; init; } = [];

    /// <summary>Figures by year.</summary>
    public IReadOnlyList<StaffYearRow> Years { get; init; } = [];

    /// <summary>Name of the linked account.</summary>
    public string AccountName { get; init; } = string.Empty;

    /// <summary>Name of the direct manager.</summary>
    public string ManagerName { get; init; } = string.Empty;

    /// <summary>Whether the organization is under legal hold.</summary>
    public bool LegalHold { get; init; }

    /// <summary>Retention term in months after leaving; <c>0</c> is not set.</summary>
    public int RetentionMonths { get; init; }

    /// <summary>The organization's encrypted check value, once a protected value was stored.</summary>
    public byte[]? KeyCheck { get; init; }
}
