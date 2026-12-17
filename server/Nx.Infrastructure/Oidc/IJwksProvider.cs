// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Oidc;

/// <summary>
/// Resolves RSA public keys from an OIDC provider's JWKS endpoint with caching and rate-limited refresh.
/// </summary>
public interface IJwksProvider
{
    /// <summary>
    /// Looks up the RSA public key parameters for <paramref name="kid"/> and <paramref name="provider"/>.
    /// </summary>
    Task<RSAParameters?> GetRsaKeyAsync(IdentityProviderKind provider, string kid, CancellationToken ct = default);
}
