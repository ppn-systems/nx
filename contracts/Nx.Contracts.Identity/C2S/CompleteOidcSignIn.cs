// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Completes OIDC sign-in on the pre-auth connection using either an ID token or a PKCE authorization code.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CompleteOidcSignIn : PacketBase<CompleteOidcSignIn>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.CompleteOidcSignIn;

    /// <summary>OpenID Connect provider that issued the credential.</summary>
    [SerializeOrder(0)]
    public OidcProvider Provider { get; set; }

    /// <summary>Raw ID token JWT (variant B / sandbox), or empty when redeeming <see cref="AuthorizationCode"/>.</summary>
    [SerializeOrder(1)]
    public string IdToken { get; set; } = string.Empty;

    /// <summary>OAuth authorization code (variant A), or empty when sending <see cref="IdToken"/>.</summary>
    [SerializeOrder(2)]
    public string AuthorizationCode { get; set; } = string.Empty;

    /// <summary>PKCE S256 code verifier paired with <see cref="AuthorizationCode"/>.</summary>
    [SerializeOrder(3)]
    public string CodeVerifier { get; set; } = string.Empty;

    /// <summary>Loopback or app redirect URI used when requesting <see cref="AuthorizationCode"/>.</summary>
    [SerializeOrder(4)]
    public string RedirectUri { get; set; } = string.Empty;

    /// <summary>Client-generated persistent device identifier stored in OS secure storage.</summary>
    [SerializeOrder(5)]
    public Guid DeviceId { get; set; }

    /// <summary>Human-readable device label shown in the member's active sessions list.</summary>
    [SerializeOrder(6)]
    public string DeviceName { get; set; } = string.Empty;

    /// <summary>Optional organization slug hint from the server/org picker.</summary>
    [SerializeOrder(7)]
    public string OrganizationSlugHint { get; set; } = string.Empty;
}
