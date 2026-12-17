// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Oidc;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Oidc;

/// <summary>
/// Local development-only <see cref="IOidcTokenVerifier"/> that accepts synthetic
/// <c>sandbox|issuerKey|subject|email|displayName|nonce</c> tokens.
/// Strictly gated on <c>Environment == Development</c> and throws in all other environments.
/// </summary>
public sealed class SandboxOidcVerifier : IOidcTokenVerifier
{
    /// <summary>Initializes a new <see cref="SandboxOidcVerifier"/>.</summary>
    public SandboxOidcVerifier(string environmentName)
    {
        if (!string.Equals(environmentName, "Development", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("SandboxOidcVerifier is strictly forbidden outside the Development environment.");
        }
    }

    /// <inheritdoc />
    public Task<OidcVerificationOutcome> VerifyAsync(OidcVerificationRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _ = ct;

        string[] parts = request.IdToken.Split('|');
        if (parts.Length != 6 || !string.Equals(parts[0], "sandbox", StringComparison.Ordinal))
        {
            return Task.FromResult(OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "invalid_sandbox_token"));
        }

        string issuerKey = parts[1].Trim();
        string subject = parts[2].Trim();
        string rawEmail = parts[3].Trim();
        string displayName = parts[4].Trim();
        string nonce = parts[5].Trim();

        bool nonceMatched = false;
        for (int i = 0; i < request.AllowedNonces.Count; i++)
        {
            if (string.Equals(request.AllowedNonces[i], nonce, StringComparison.Ordinal))
            {
                nonceMatched = true;
                break;
            }
        }

        if (!nonceMatched)
        {
            return Task.FromResult(OidcVerificationOutcome.Fail(OidcVerificationStatus.NonceMismatch, "sandbox_nonce_mismatch"));
        }

        if (string.IsNullOrEmpty(issuerKey) || string.IsNullOrEmpty(subject))
        {
            return Task.FromResult(OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "sandbox_missing_subject"));
        }

        _ = EmailAddressNormalizer.TryNormalize(rawEmail, out string normalizedEmail);
        string? googleHostedDomain = null;
        if (request.Provider == IdentityProviderKind.Google && !string.IsNullOrEmpty(normalizedEmail))
        {
            int atIndex = normalizedEmail.IndexOf('@', StringComparison.Ordinal);
            if (atIndex >= 0 && atIndex < normalizedEmail.Length - 1)
            {
                string domain = normalizedEmail[(atIndex + 1)..];
                if (!string.Equals(domain, "gmail.com", StringComparison.Ordinal))
                {
                    googleHostedDomain = domain;
                }
            }
        }

        return Task.FromResult(OidcVerificationOutcome.Success(new VerifiedOidcClaims
        {
            Provider = request.Provider,
            IssuerKey = issuerKey,
            Subject = subject,
            EmailNormalized = string.IsNullOrEmpty(normalizedEmail) ? null : normalizedEmail,
            EmailVerified = true,
            GoogleHostedDomain = googleHostedDomain,
            EntraTenantId = request.Provider == IdentityProviderKind.MicrosoftEntra ? issuerKey : null,
            DisplayName = string.IsNullOrEmpty(displayName) ? null : displayName,
            Nonce = nonce,
        }));
    }
}
