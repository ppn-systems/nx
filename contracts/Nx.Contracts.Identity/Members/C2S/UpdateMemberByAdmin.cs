// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Members.C2S;

/// <summary>
/// Organization-admin request editing a member's display name and email. It carries only what the administrator changed:
/// an empty field means "leave as it is", and both empty is invalid.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpdateMemberByAdmin : PacketBase<UpdateMemberByAdmin>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="DisplayName"/>; must equal <c>IdentityValidationPolicy.MaxDisplayNameLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxDisplayName = 80 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Email"/>; must equal <c>IdentityValidationPolicy.MaxEmailLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxEmail = 254 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.UpdateMemberByAdmin;

    /// <summary>Target member identifier.</summary>
    [SerializeOrder(0)]
    public Guid TargetMemberId { get; set; }

    /// <summary>New display name, or empty to keep the stored one.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>New email address, or empty to keep the stored one.</summary>
    [SerializeOrder(2)]
    public string Email { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.DisplayName, MaxDisplayName))
        {
            failureReason = "DisplayName exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Email, MaxEmail))
        {
            failureReason = "Email exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
