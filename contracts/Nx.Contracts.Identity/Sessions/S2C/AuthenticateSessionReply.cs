// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Sessions.S2C;

/// <summary>
/// Reply to <see cref="C2S.AuthenticateSession"/> carrying the rotated session token and authenticated principal.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AuthenticateSessionReply : PacketBase<AuthenticateSessionReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.AuthenticateSessionReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Coarse failure classification when <see cref="Status"/> is not <see cref="OpStatus.Ok"/>.</summary>
    [SerializeOrder(1)]
    public IdentityAuthFailure Failure { get; set; }

    /// <summary>Newly rotated opaque device session token (<c>nxs_...</c>).</summary>
    [SerializeOrder(2)]
    public string RotatedSessionToken { get; set; } = string.Empty;

    /// <summary>Authenticated principal; all fields empty on failure.</summary>
    [SerializeOrder(3)]
    public SessionPrincipalWire Principal { get; set; } = SessionPrincipalWire.Create();

    /// <summary>Whether the member must change the password before anything else.</summary>
    [SerializeOrder(4)]
    public bool MustChangePassword { get; set; }
}
