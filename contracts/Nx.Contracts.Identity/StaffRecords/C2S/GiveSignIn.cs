// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Roles;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Makes the account of a person who has a staff record and joins the two.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GiveSignIn : PacketBase<GiveSignIn>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Email"/>.</summary>
    public const int MaxEmail = 254 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="DisplayName"/>.</summary>
    public const int MaxDisplayName = 80 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Password"/>.</summary>
    public const int MaxPassword = 256;

    /// <summary>Wire-level bound for <see cref="RoleGrants"/>.</summary>
    public const int MaxRoleGrants = 16;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.GiveSignIn;

    /// <summary>The record.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Version of the record the caller read.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Sign-in e-mail.</summary>
    [SerializeOrder(2)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Display name of the account.</summary>
    [SerializeOrder(3)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Initial password.</summary>
    [SerializeOrder(4)]
    public string Password { get; set; } = string.Empty;

    /// <summary>True to require a new password after the first sign-in.</summary>
    [SerializeOrder(5)]
    public bool MustChangePassword { get; set; }

    /// <summary>Roles; empty = the server assigns <c>member</c>.</summary>
    [SerializeOrder(6)]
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

        if (!WireBounds.Within(this.Password, MaxPassword))
        {
            failureReason = "Password exceeds the wire bound.";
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
