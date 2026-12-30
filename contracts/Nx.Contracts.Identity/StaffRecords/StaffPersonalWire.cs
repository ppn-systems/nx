// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;
using Nx.Contracts.Identity.Members;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Personal section of a staff record.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffPersonalWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffPersonalWire Create() => new();

    /// <summary>Name.</summary>
    [SerializeOrder(0)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gender.</summary>
    [SerializeOrder(1)]
    public MemberGender Gender { get; set; }

    /// <summary>Birth date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(2)]
    public int BirthDate { get; set; }

    /// <summary>Nationality.</summary>
    [SerializeOrder(3)]
    public string Nationality { get; set; } = string.Empty;

    /// <summary>Residence.</summary>
    [SerializeOrder(4)]
    public string Residence { get; set; } = string.Empty;

    /// <summary>Phone number.</summary>
    [SerializeOrder(5)]
    public string Phone { get; set; } = string.Empty;

    /// <summary>Name of the emergency contact.</summary>
    [SerializeOrder(6)]
    public string EmergencyName { get; set; } = string.Empty;

    /// <summary>Relation of the emergency contact.</summary>
    [SerializeOrder(7)]
    public string EmergencyRelation { get; set; } = string.Empty;

    /// <summary>Phone number of the emergency contact.</summary>
    [SerializeOrder(8)]
    public string EmergencyPhone { get; set; } = string.Empty;

    /// <summary>Contact e-mail.</summary>
    [SerializeOrder(9)]
    public string Email { get; set; } = string.Empty;
}
