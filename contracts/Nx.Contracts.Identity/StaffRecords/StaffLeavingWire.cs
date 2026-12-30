// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Leaving section of a staff record.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffLeavingWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffLeavingWire Create() => new();

    /// <summary>Leaving date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(0)]
    public int Date { get; set; }

    /// <summary>Reason.</summary>
    [SerializeOrder(1)]
    public string Reason { get; set; } = string.Empty;
}
