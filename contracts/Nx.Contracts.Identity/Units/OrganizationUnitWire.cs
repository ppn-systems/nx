// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Units;

/// <summary>Wire representation of an organization unit and its managed room.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OrganizationUnitWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static OrganizationUnitWire Create() => new();

    /// <summary>Unit identifier.</summary>
    [SerializeOrder(0)]
    public Guid UnitId { get; set; }

    /// <summary>Unit kind (immutable after creation).</summary>
    [SerializeOrder(1)]
    public OrganizationUnitKind Kind { get; set; } = OrganizationUnitKind.None;

    /// <summary>Unit display name (also the managed room name).</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Identifier of the managed private channel mirroring the unit.</summary>
    [SerializeOrder(3)]
    public Guid RoomId { get; set; }

    /// <summary>Number of assigned members.</summary>
    [SerializeOrder(4)]
    public int MemberCount { get; set; }
}
