// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>One reminder of the list.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffReminderRowWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffReminderRowWire Create() => new();

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Name of the person.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Employee code.</summary>
    [SerializeOrder(2)]
    public string EmployeeCode { get; set; } = string.Empty;

    /// <summary>The kind.</summary>
    [SerializeOrder(3)]
    public StaffReminderKind Kind { get; set; }

    /// <summary>Whether the contract is for probation.</summary>
    [SerializeOrder(4)]
    public bool Probation { get; set; }

    /// <summary>The expiry date, or the first day past the term, as <c>yyyymmdd</c>.</summary>
    [SerializeOrder(5)]
    public int DueDate { get; set; }

    /// <summary>The day a hidden reminder comes back, as <c>yyyymmdd</c>; <c>0</c> when it is not hidden.</summary>
    [SerializeOrder(6)]
    public int HiddenUntil { get; set; }

    /// <summary>For one that is not hidden, the day it comes back if this caller hides it now; <c>0</c> when they cannot.</summary>
    [SerializeOrder(7)]
    public int ReturnsOn { get; set; }
}
