// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Domain.Identity;

namespace Nx.Abstractions.Oidc;

/// <summary>
/// Verified OpenID Connect identity claims extracted after cryptographic ID-token validation.
/// </summary>
public sealed record VerifiedOidcClaims
{
    /// <summary>Identity provider that issued the token.</summary>
    public required IdentityProviderKind Provider { get; init; }

    /// <summary>Immutable issuer key (<c>google</c> or Entra <c>tid</c>).</summary>
    public required string IssuerKey { get; init; }

    /// <summary>Immutable subject identifier (<c>sub</c> for Google, <c>oid</c> for Entra).</summary>
    public required string Subject { get; init; }

    /// <summary>Normalized email address if present and valid.</summary>
    public string? EmailNormalized { get; init; }

    /// <summary>Whether the provider attested email ownership (<c>email_verified</c>).</summary>
    public bool EmailVerified { get; init; }

    /// <summary>Google Workspace hosted domain (<c>hd</c> claim), if present.</summary>
    public string? GoogleHostedDomain { get; init; }

    /// <summary>Microsoft Entra tenant ID (<c>tid</c> claim), if present.</summary>
    public string? EntraTenantId { get; init; }

    /// <summary>Display name hint from the ID token.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Verified <c>nonce</c> claim extracted from the ID token.</summary>
    public string Nonce { get; init; } = string.Empty;
}
