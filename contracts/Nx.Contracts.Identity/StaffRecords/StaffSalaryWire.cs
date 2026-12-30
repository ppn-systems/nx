// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>One opened salary.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffSalaryWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffSalaryWire Create() => new();

    /// <summary>Pay row id.</summary>
    [SerializeOrder(0)]
    public Guid RowId { get; set; }

    /// <summary>Salary; <c>0</c> when it cannot be read.</summary>
    [SerializeOrder(1)]
    public long Amount { get; set; }

    /// <summary>Whether the stored value could be opened.</summary>
    [SerializeOrder(2)]
    public bool Readable { get; set; }
}
