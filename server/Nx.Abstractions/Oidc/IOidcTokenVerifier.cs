// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.Abstractions.Oidc;

/// <summary>
/// Verifies Google or Microsoft Entra OIDC credentials server-side.
/// </summary>
public interface IOidcTokenVerifier
{
    /// <summary>
    /// Validates an ID token (or redeems an authorization code with PKCE) and checks the server nonce.
    /// </summary>
    Task<OidcVerificationOutcome> VerifyAsync(OidcVerificationRequest request, CancellationToken ct = default);
}
