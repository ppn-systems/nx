// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.S2C;

/// <summary>
/// Reply to <see cref="C2S.BeginOidcSignIn"/> carrying the connection-bound single-use OIDC nonce.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class BeginOidcSignInReply : PacketBase<BeginOidcSignInReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.BeginOidcSignInReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Coarse failure classification when <see cref="Status"/> is not <see cref="OpStatus.Ok"/>.</summary>
    [SerializeOrder(1)]
    public IdentityAuthFailure Failure { get; set; }

    /// <summary>Single-use server-minted OIDC nonce.</summary>
    [SerializeOrder(2)]
    public string Nonce { get; set; } = string.Empty;

    /// <summary>Nonce expiration timestamp in Unix milliseconds (UTC).</summary>
    [SerializeOrder(3)]
    public long ExpiresAtUnixMs { get; set; }
}
