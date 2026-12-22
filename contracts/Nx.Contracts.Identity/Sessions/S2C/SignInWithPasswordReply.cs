// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Sessions.S2C;

/// <summary>
/// Reply to <see cref="C2S.SignInWithPassword"/> carrying the session token and effective RBAC permissions.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SignInWithPasswordReply : PacketBase<SignInWithPasswordReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SignInWithPasswordReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Coarse failure classification when <see cref="Status"/> is not <see cref="OpStatus.Ok"/>.</summary>
    [SerializeOrder(1)]
    public IdentityAuthFailure Failure { get; set; }

    /// <summary>Opaque per-device session token prefixed with <c>nxs_</c>.</summary>
    [SerializeOrder(2)]
    public string SessionToken { get; set; } = string.Empty;

    /// <summary>Authenticated principal; all fields empty on failure.</summary>
    [SerializeOrder(3)]
    public SessionPrincipalWire Principal { get; set; } = SessionPrincipalWire.Create();

    /// <summary>True when the member must change their temporary password.</summary>
    [SerializeOrder(4)]
    public bool MustChangePassword { get; set; }

    /// <summary>Optional home node WebSocket URL (sign-in only; the resume reply never carries it).</summary>
    [SerializeOrder(5)]
    public string HomeNodeWebSocketUrl { get; set; } = string.Empty;
}
