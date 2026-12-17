// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Oidc;

/// <summary>
/// Redeems an OAuth 2.0 authorization code with PKCE at the IdP token endpoint and returns the raw ID token.
/// </summary>
public interface IOidcCodeExchanger
{
    /// <summary>Exchanges <paramref name="authorizationCode"/> for an ID token.</summary>
    Task<string?> ExchangeCodeForIdTokenAsync(
        IdentityProviderKind provider,
        string authorizationCode,
        string codeVerifier,
        string redirectUri,
        CancellationToken ct = default);
}
