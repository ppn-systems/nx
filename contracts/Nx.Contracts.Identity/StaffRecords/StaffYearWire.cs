// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Days off and overtime hours of a year.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffYearWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffYearWire Create() => new();

    /// <summary>Row id.</summary>
    [SerializeOrder(0)]
    public Guid RowId { get; set; }

    /// <summary>Year.</summary>
    [SerializeOrder(1)]
    public int Year { get; set; }

    /// <summary>Days off, in tenths.</summary>
    [SerializeOrder(2)]
    public int DaysOffTenths { get; set; }

    /// <summary>Overtime hours, in tenths.</summary>
    [SerializeOrder(3)]
    public int OvertimeTenths { get; set; }
}
