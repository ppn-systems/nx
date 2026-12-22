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
/// Authenticates an existing device session token after <c>WireHello</c> succeeds and triggers token rotation.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AuthenticateSession : PacketBase<AuthenticateSession>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="SessionToken"/>; must equal <c>SessionToken.MaxTokenLength</c>.</summary>
    public const int MaxSessionToken = 128;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.AuthenticateSession;

    /// <summary>Current opaque device session token (<c>nxs_...</c>).</summary>
    [SerializeOrder(0)]
    public string SessionToken { get; set; } = string.Empty;

    /// <summary>Client device identifier bound to the session.</summary>
    [SerializeOrder(1)]
    public Guid DeviceId { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.SessionToken, MaxSessionToken))
        {
            failureReason = "SessionToken exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
