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
/// Organization-admin request resetting a member's password; the member must change it on next sign-in.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ResetMemberPassword : PacketBase<ResetMemberPassword>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="NewPassword"/>; must equal <c>IdentityValidationPolicy.MaxPasswordLength</c>.</summary>
    public const int MaxNewPassword = 256;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ResetMemberPassword;

    /// <summary>Target member identifier.</summary>
    [SerializeOrder(0)]
    public Guid TargetMemberId { get; set; }

    /// <summary>Temporary password (cleared server-side after use).</summary>
    [SerializeOrder(1)]
    public string NewPassword { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.NewPassword, MaxNewPassword))
        {
            failureReason = "NewPassword exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
