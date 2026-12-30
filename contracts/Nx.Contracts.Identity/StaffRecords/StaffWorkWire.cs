// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Work section of a staff record.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffWorkWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffWorkWire Create() => new();

    /// <summary>Employee code.</summary>
    [SerializeOrder(0)]
    public string EmployeeCode { get; set; } = string.Empty;

    /// <summary>Position.</summary>
    [SerializeOrder(1)]
    public string Position { get; set; } = string.Empty;

    /// <summary>Department.</summary>
    [SerializeOrder(2)]
    public string Department { get; set; } = string.Empty;

    /// <summary>Start date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(3)]
    public int StartDate { get; set; }

    /// <summary>Qualification.</summary>
    [SerializeOrder(4)]
    public string Qualification { get; set; } = string.Empty;

    /// <summary>Skill grade.</summary>
    [SerializeOrder(5)]
    public string SkillGrade { get; set; } = string.Empty;

    /// <summary>Record of the direct manager, or empty.</summary>
    [SerializeOrder(6)]
    public Guid ManagerRecordId { get; set; }

    /// <summary>Name of the direct manager.</summary>
    [SerializeOrder(7)]
    public string ManagerName { get; set; } = string.Empty;
}
