// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Roles;

namespace Nx.Contracts.Identity.Members.C2S;

/// <summary>
/// Organization-admin request pre-provisioning a member account with optional initial password and RBAC roles.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ProvisionMember : PacketBase<ProvisionMember>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Email"/>; must equal <c>IdentityValidationPolicy.MaxEmailLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxEmail = 254 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="DisplayName"/>; must equal <c>IdentityValidationPolicy.MaxDisplayNameLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxDisplayName = 80 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="InitialPassword"/>; must equal <c>IdentityValidationPolicy.MaxPasswordLength</c>.</summary>
    public const int MaxInitialPassword = 256;

    /// <summary>Wire-level bound for <see cref="RoleGrants"/>; must equal <c>RoleAuthorizationPolicy.MaxRolesPerMember</c>.</summary>
    public const int MaxRoleGrants = 16;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ProvisionMember;

    /// <summary>Member email address.</summary>
    [SerializeOrder(0)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Member display name.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Initial temporary password; required and validated by <c>IdentityValidationPolicy.IsValidPassword</c>.</summary>
    [SerializeOrder(2)]
    public string InitialPassword { get; set; } = string.Empty;

    /// <summary>True to require password rotation after first sign-in.</summary>
    [SerializeOrder(3)]
    public bool MustChangePassword { get; set; }

    /// <summary>Assigned RBAC role grants; empty = the server assigns <c>member</c>.</summary>
    [SerializeOrder(4)]
    public RoleGrantWire[] RoleGrants { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Email, MaxEmail))
        {
            failureReason = "Email exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.DisplayName, MaxDisplayName))
        {
            failureReason = "DisplayName exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.InitialPassword, MaxInitialPassword))
        {
            failureReason = "InitialPassword exceeds the wire bound.";
            return false;
        }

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

        failureReason = null;
        return true;
    }
}
