// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Sessions.C2S;

/// <summary>
/// Signs in a pre-provisioned member using their organization slug, email, and password.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SignInWithPassword : PacketBase<SignInWithPassword>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="OrganizationSlug"/>; must equal <c>IdentityValidationPolicy.MaxSlugLength</c>.</summary>
    public const int MaxOrganizationSlug = 48;

    /// <summary>Wire-level bound for <see cref="Email"/>; must equal <c>IdentityValidationPolicy.MaxEmailLength</c>.</summary>
    public const int MaxEmail = 254;

    /// <summary>Wire-level bound for <see cref="Password"/>; must equal <c>IdentityValidationPolicy.MaxPasswordLength</c>.</summary>
    public const int MaxPassword = 256;

    /// <summary>Wire-level bound for <see cref="DeviceName"/>; must equal <c>IdentityValidationPolicy.MaxDeviceNameLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxDeviceName = 80 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SignInWithPassword;

    /// <summary>Target organization slug.</summary>
    [SerializeOrder(0)]
    public string OrganizationSlug { get; set; } = string.Empty;

    /// <summary>Member email address.</summary>
    [SerializeOrder(1)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Plaintext password (sent exclusively over an X25519 + AEAD encrypted Nalix channel).</summary>
    [SerializeOrder(2)]
    public string Password { get; set; } = string.Empty;

    /// <summary>Client-generated persistent device identifier.</summary>
    [SerializeOrder(3)]
    public Guid DeviceId { get; set; }

    /// <summary>Human-readable device label.</summary>
    [SerializeOrder(4)]
    public string DeviceName { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.OrganizationSlug, MaxOrganizationSlug))
        {
            failureReason = "OrganizationSlug exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Email, MaxEmail))
        {
            failureReason = "Email exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Password, MaxPassword))
        {
            failureReason = "Password exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.DeviceName, MaxDeviceName))
        {
            failureReason = "DeviceName exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
