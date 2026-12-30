// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>A pay row; the salary itself is never here.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffPayWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffPayWire Create() => new();

    /// <summary>Row id.</summary>
    [SerializeOrder(0)]
    public Guid RowId { get; set; }

    /// <summary>Effective date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(1)]
    public int EffectiveDate { get; set; }

    /// <summary>Whether a salary is entered.</summary>
    [SerializeOrder(2)]
    public bool HasSalary { get; set; }

    /// <summary>Pay grade.</summary>
    [SerializeOrder(3)]
    public string PayGrade { get; set; } = string.Empty;
}
