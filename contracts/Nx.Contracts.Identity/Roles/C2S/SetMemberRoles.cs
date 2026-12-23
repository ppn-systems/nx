// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Roles.C2S;

/// <summary>
/// Organization-admin request replacing the RBAC roles assigned to a member in the same organization.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetMemberRoles : PacketBase<SetMemberRoles>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="RoleGrants"/>; must equal <c>RoleAuthorizationPolicy.MaxRolesPerMember</c>.</summary>
    public const int MaxRoleGrants = 16;

    /// <summary>Wire-level bound for <see cref="BaseGrants"/>; must equal <c>RoleAuthorizationPolicy.MaxRolesPerMember</c>.</summary>
    public const int MaxBaseGrants = 16;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetMemberRoles;

    /// <summary>Target member identifier.</summary>
    [SerializeOrder(0)]
    public Guid TargetMemberId { get; set; }

    /// <summary>Role grants that replace the member's current roles.</summary>
    [SerializeOrder(1)]
    public RoleGrantWire[] RoleGrants { get; set; } = [];

    /// <summary>The grants the change was based on; the change is refused when the stored live ones differ.</summary>
    [SerializeOrder(2)]
    public RoleGrantWire[] BaseGrants { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.RoleGrants, MaxRoleGrants))
        {
            failureReason = "RoleGrants exceeds the wire bound.";
            return false;
        }

        for (int i = 0; i < this.RoleGrants.Length; i++)
        {
            RoleGrantWire? item = this.RoleGrants[i];
            if (item is null || !item.IsWithinBounds())
            {
                failureReason = "RoleGrants contains an entry that exceeds the wire bound.";
                return false;
            }
        }

        if (!WireBounds.Within(this.BaseGrants, MaxBaseGrants))
        {
            failureReason = "BaseGrants exceeds the wire bound.";
            return false;
        }

        for (int i = 0; i < this.BaseGrants.Length; i++)
        {
            RoleGrantWire? item = this.BaseGrants[i];
            if (item is null || !item.IsWithinBounds())
            {
                failureReason = "BaseGrants contains an entry that exceeds the wire bound.";
                return false;
            }
        }

        failureReason = null;
        return true;
    }
}
