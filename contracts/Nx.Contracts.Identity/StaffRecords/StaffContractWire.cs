// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>A contract, or an annex of one.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffContractWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffContractWire Create() => new();

    /// <summary>Row id.</summary>
    [SerializeOrder(0)]
    public Guid RowId { get; set; }

    /// <summary>The contract of an annex; empty for a contract.</summary>
    [SerializeOrder(1)]
    public Guid ContractRowId { get; set; }

    /// <summary>Type; not given for an annex.</summary>
    [SerializeOrder(2)]
    public StaffContractType Type { get; set; }

    /// <summary>Number.</summary>
    [SerializeOrder(3)]
    public string Number { get; set; } = string.Empty;

    /// <summary>Signing date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(4)]
    public int SigningDate { get; set; }

    /// <summary>Expiry as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(5)]
    public int Expiry { get; set; }
}
