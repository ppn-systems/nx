// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Roles.C2S;

/// <summary>
/// Organization-admin request creating or updating a organization RBAC role inside the caller's organization.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertOrganizationRole : PacketBase<UpsertOrganizationRole>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Slug"/>; must equal <c>IdentityValidationPolicy.MaxSlugLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxSlug = 48 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="DisplayName"/>; must equal <c>IdentityValidationPolicy.MaxDisplayNameLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxDisplayName = 80 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Permissions"/>; must equal <c>RoleAuthorizationPolicy.MaxCustomRolePermissions</c>.</summary>
    public const int MaxPermissions = 256;

    /// <summary>Wire-level maximum length of one <see cref="Permissions"/> element (fixed product bound).</summary>
    public const int MaxPermissionsItemLength = 64;

    /// <summary>Wire-level bound for <see cref="Inherits"/>; must equal <c>RoleAuthorizationPolicy.MaxCustomRoleInherits</c>.</summary>
    public const int MaxInherits = 16;

    /// <summary>Wire-level maximum length of one <see cref="Inherits"/> element (fixed product bound).</summary>
    public const int MaxInheritsItemLength = 64;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.UpsertOrganizationRole;

    /// <summary>Canonical lowercase role slug.</summary>
    [SerializeOrder(0)]
    public string Slug { get; set; } = string.Empty;

    /// <summary>Display name of the organization role.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Priority rank (must be strictly less than the caller's maximum priority unless Owner).</summary>
    [SerializeOrder(2)]
    public short RolePriority { get; set; }

    /// <summary>Permission nodes granted by this role (subset of caller's permissions).</summary>
    [SerializeOrder(3)]
    public string[] Permissions { get; set; } = [];

    /// <summary>Optional parent role slugs inherited by this role.</summary>
    [SerializeOrder(4)]
    public string[] Inherits { get; set; } = [];

    /// <summary>The revision of the role this change was based on; <c>0</c> says the role is new.</summary>
    [SerializeOrder(5)]
    public long BaseRevision { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Slug, MaxSlug))
        {
            failureReason = "Slug exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.DisplayName, MaxDisplayName))
        {
            failureReason = "DisplayName exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.WithinItems(this.Permissions, MaxPermissions, MaxPermissionsItemLength))
        {
            failureReason = "Permissions exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.WithinItems(this.Inherits, MaxInherits, MaxInheritsItemLength))
        {
            failureReason = "Inherits exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
