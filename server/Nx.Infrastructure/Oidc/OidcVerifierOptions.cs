// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace Nx.Infrastructure.Oidc;

/// <summary>
/// Configuration options for <see cref="OidcJwtVerifier"/>.
/// </summary>
public sealed class OidcVerifierOptions
{
    /// <summary>Allowed Google OAuth client IDs (<c>aud</c>).</summary>
    public IReadOnlyList<string> GoogleClientIds { get; init; } = [];

    /// <summary>Allowed Microsoft Entra OAuth client IDs (<c>aud</c>).</summary>
    public IReadOnlyList<string> EntraClientIds { get; init; } = [];

    /// <summary>Google JWKS endpoint URI.</summary>
    public Uri GoogleJwksUri { get; init; } = new("https://www.googleapis.com/oauth2/v3/certs");

    /// <summary>Microsoft Entra multi-tenant JWKS endpoint URI.</summary>
    public Uri EntraJwksUri { get; init; } = new("https://login.microsoftonline.com/common/discovery/v2.0/keys");

    /// <summary>Google OAuth token endpoint URI.</summary>
    public Uri GoogleTokenEndpoint { get; init; } = new("https://oauth2.googleapis.com/token");

    /// <summary>Microsoft Entra multi-tenant OAuth token endpoint URI.</summary>
    public Uri EntraTokenEndpoint { get; init; } = new("https://login.microsoftonline.com/organizations/oauth2/v2.0/token");

    /// <summary>Optional Google Web client secret when redeeming authorization codes server-side.</summary>
    public string? GoogleClientSecret { get; init; }
}
