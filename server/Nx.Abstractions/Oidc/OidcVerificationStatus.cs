// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Oidc;

/// <summary>
/// Outcome status of OIDC ID-token verification.
/// </summary>
public enum OidcVerificationStatus
{
    /// <summary>Token signature, claims, and nonce are valid.</summary>
    Verified = 0,

    /// <summary>Token was malformed, expired, unsigned, or failed signature/audience/issuer validation.</summary>
    InvalidToken = 1,

    /// <summary>Token nonce did not match the connection-bound server nonce.</summary>
    NonceMismatch = 2,

    /// <summary>Token tenant or hosted domain is not permitted.</summary>
    TenantNotAllowed = 3,

    /// <summary>JWKS or token endpoint could not be reached.</summary>
    ProviderUnavailable = 4,
}
