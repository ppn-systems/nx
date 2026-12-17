// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Requests a single-use server nonce bound to the current connection before starting an OIDC sign-in flow.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class BeginOidcSignIn : PacketBase<BeginOidcSignIn>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.BeginOidcSignIn;

    /// <summary>Target OpenID Connect provider.</summary>
    [SerializeOrder(0)]
    public OidcProvider Provider { get; set; }
}
