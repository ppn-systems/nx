// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Oidc;

/// <summary>
/// Input parameters for verifying an OIDC sign-in credential.
/// </summary>
public sealed record OidcVerificationRequest
{
    /// <summary>Target OpenID Connect provider.</summary>
    public required IdentityProviderKind Provider { get; init; }

    /// <summary>Active single-use server nonces bound to the current connection.</summary>
    public required IReadOnlyList<string> AllowedNonces { get; init; }

    /// <summary>Raw ID token JWT, or empty when redeeming <see cref="AuthorizationCode"/>.</summary>
    public string IdToken { get; init; } = string.Empty;

    /// <summary>OAuth authorization code, or empty when validating <see cref="IdToken"/> directly.</summary>
    public string AuthorizationCode { get; init; } = string.Empty;

    /// <summary>PKCE S256 code verifier paired with <see cref="AuthorizationCode"/>.</summary>
    public string CodeVerifier { get; init; } = string.Empty;

    /// <summary>Redirect URI used when obtaining <see cref="AuthorizationCode"/>.</summary>
    public string RedirectUri { get; init; } = string.Empty;
}
