// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Application command for completing OIDC sign-in on a pre-authenticated connection.
/// </summary>
public sealed record CompleteOidcSignInCommand
{
    /// <summary>Nalix connection key.</summary>
    public required ulong ConnectionKey { get; init; }

    /// <summary>Target OpenID Connect provider.</summary>
    public required IdentityProviderKind Provider { get; init; }

    /// <summary>Raw ID token JWT, or empty when redeeming <see cref="AuthorizationCode"/>.</summary>
    public string IdToken { get; init; } = string.Empty;

    /// <summary>OAuth authorization code, or empty when validating <see cref="IdToken"/>.</summary>
    public string AuthorizationCode { get; init; } = string.Empty;

    /// <summary>PKCE S256 code verifier.</summary>
    public string CodeVerifier { get; init; } = string.Empty;

    /// <summary>OAuth redirect URI.</summary>
    public string RedirectUri { get; init; } = string.Empty;

    /// <summary>Client device identifier.</summary>
    public required Guid DeviceId { get; init; }

    /// <summary>Human-readable device label.</summary>
    public string DeviceName { get; init; } = string.Empty;

    /// <summary>Optional organization slug hint.</summary>
    public string OrganizationSlugHint { get; init; } = string.Empty;
}
