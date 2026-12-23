// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.Sessions;

/// <summary>
/// Packable authenticated principal shared by the sign-in and session-resume replies.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SessionPrincipalWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static SessionPrincipalWire Create() => new();

    /// <summary>Authenticated organization identifier.</summary>
    [SerializeOrder(0)]
    public Guid OrganizationId { get; set; }

    /// <summary>Authenticated member identifier inside <see cref="OrganizationId"/>.</summary>
    [SerializeOrder(1)]
    public Guid MemberId { get; set; }

    /// <summary>Authenticated device session identifier.</summary>
    [SerializeOrder(2)]
    public Guid DeviceSessionId { get; set; }

    /// <summary>Member display name.</summary>
    [SerializeOrder(3)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Assigned RBAC role slugs for this member (empty on failure).</summary>
    [SerializeOrder(4)]
    public string[] RoleSlugs { get; set; } = [];

    /// <summary>Flattened effective RBAC permission nodes for UI gating (empty on failure).</summary>
    [SerializeOrder(5)]
    public string[] EffectivePermissions { get; set; } = [];

    /// <summary>Server-computed organization Admin/Owner flag (false on failure); clients never derive it from role slugs.</summary>
    [SerializeOrder(6)]
    public bool IsOrganizationAdmin { get; set; }

    /// <summary>Display name of the organization (empty on failure).</summary>
    [SerializeOrder(7)]
    public string OrganizationName { get; set; } = string.Empty;

    /// <summary>Storage object of the organization logo, or <see cref="Guid.Empty"/> when there is none.</summary>
    [SerializeOrder(8)]
    public Guid OrganizationLogoObjectId { get; set; }
}
