// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>One row of the list of staff records; it holds no protected value.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffRecordRowWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffRecordRowWire Create() => new();

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Employee code.</summary>
    [SerializeOrder(2)]
    public string EmployeeCode { get; set; } = string.Empty;

    /// <summary>Position.</summary>
    [SerializeOrder(3)]
    public string Position { get; set; } = string.Empty;

    /// <summary>Department.</summary>
    [SerializeOrder(4)]
    public string Department { get; set; } = string.Empty;

    /// <summary>Start date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(5)]
    public int StartDate { get; set; }

    /// <summary>Leaving date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(6)]
    public int LeavingDate { get; set; }

    /// <summary>Whether an account is linked.</summary>
    [SerializeOrder(7)]
    public bool IsLinked { get; set; }

    /// <summary>Expiry of the contract that counts as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(8)]
    public int ContractExpiry { get; set; }

    /// <summary>Fields of the legal minimum the record lacks.</summary>
    [SerializeOrder(9)]
    public StaffMissingFields Missing { get; set; }
}
