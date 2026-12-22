// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Sessions.C2S;

/// <summary>
/// Authenticated member request changing their own password.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChangeOwnPassword : PacketBase<ChangeOwnPassword>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="CurrentPassword"/>; must equal <c>IdentityValidationPolicy.MaxPasswordLength</c>.</summary>
    public const int MaxCurrentPassword = 256;

    /// <summary>Wire-level bound for <see cref="NewPassword"/>; must equal <c>IdentityValidationPolicy.MaxPasswordLength</c>.</summary>
    public const int MaxNewPassword = 256;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ChangeOwnPassword;

    /// <summary>Current password.</summary>
    [SerializeOrder(0)]
    public string CurrentPassword { get; set; } = string.Empty;

    /// <summary>New password.</summary>
    [SerializeOrder(1)]
    public string NewPassword { get; set; } = string.Empty;

    /// <summary>When true, revokes all other active device sessions for the caller.</summary>
    [SerializeOrder(2)]
    public bool RevokeOtherSessions { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.CurrentPassword, MaxCurrentPassword))
        {
            failureReason = "CurrentPassword exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.NewPassword, MaxNewPassword))
        {
            failureReason = "NewPassword exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
