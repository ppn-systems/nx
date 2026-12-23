// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.Roles;

/// <summary>
/// Wire representation of a system or custom RBAC role inside an organization.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OrganizationRoleDefinitionWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static OrganizationRoleDefinitionWire Create() => new();

    /// <summary>Unique role identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoleId { get; set; }

    /// <summary>Canonical lowercase role slug (e.g. <c>owner</c>, <c>admin</c>, <c>team-lead</c>).</summary>
    [SerializeOrder(1)]
    public string Slug { get; set; } = string.Empty;

    /// <summary>Human-readable role display name.</summary>
    [SerializeOrder(2)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Numeric priority rank used for anti-escalation checks (<c>0..255</c>).</summary>
    [SerializeOrder(3)]
    public short Priority { get; set; }

    /// <summary>True when this role is a built-in system role that cannot be deleted.</summary>
    [SerializeOrder(4)]
    public bool IsSystem { get; set; }

    /// <summary>Permission nodes granted by this role (e.g. <c>chat.channel.*</c>).</summary>
    [SerializeOrder(5)]
    public string[] Permissions { get; set; } = [];

    /// <summary>Canonical lowercase parent role slugs inherited by this role.</summary>
    [SerializeOrder(6)]
    public string[] Inherits { get; set; } = [];

    /// <summary>Number raised by every write of the role; a change or deletion names the one it was based on.</summary>
    [SerializeOrder(7)]
    public long Revision { get; set; }
}
