// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Oidc;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Oidc;

/// <summary>
/// Pure .NET 10 BCL (<see cref="RSA"/> + source-generated <see cref="System.Text.Json"/>) OIDC ID-token verifier
/// for Google and Microsoft Entra ID (Native AOT-safe with zero external JWT libraries).
/// </summary>
public sealed class OidcJwtVerifier : IOidcTokenVerifier
{
    private const long ClockSkewSeconds = 300;
    private const long MaxTokenAgeSeconds = 600;

    private readonly IJwksProvider _jwksProvider;
    private readonly IOidcCodeExchanger? _codeExchanger;
    private readonly OidcVerifierOptions _options;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="OidcJwtVerifier"/>.</summary>
    public OidcJwtVerifier(
        IJwksProvider jwksProvider,
        OidcVerifierOptions options,
        IOidcCodeExchanger? codeExchanger = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(jwksProvider);
        ArgumentNullException.ThrowIfNull(options);
        _jwksProvider = jwksProvider;
        _options = options;
        _codeExchanger = codeExchanger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<OidcVerificationOutcome> VerifyAsync(OidcVerificationRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        string idToken = request.IdToken;
        if (string.IsNullOrWhiteSpace(idToken) && !string.IsNullOrWhiteSpace(request.AuthorizationCode))
        {
            if (_codeExchanger is null)
            {
                return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "code_exchange_unavailable");
            }

            try
            {
                string? redeemed = await _codeExchanger.ExchangeCodeForIdTokenAsync(
                    request.Provider,
                    request.AuthorizationCode,
                    request.CodeVerifier,
                    request.RedirectUri,
                    ct).ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(redeemed))
                {
                    return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "code_exchange_failed");
                }

                idToken = redeemed;
            }
            catch (HttpRequestException)
            {
                return OidcVerificationOutcome.Fail(OidcVerificationStatus.ProviderUnavailable, "token_endpoint_unreachable");
            }
        }

        if (string.IsNullOrWhiteSpace(idToken))
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "missing_id_token");
        }

        string[] parts = idToken.Split('.');
        if (parts.Length != 3
            || !HttpJwksProvider.TryDecodeBase64Url(parts[0], out byte[] headerBytes)
            || !HttpJwksProvider.TryDecodeBase64Url(parts[1], out byte[] payloadBytes)
            || !HttpJwksProvider.TryDecodeBase64Url(parts[2], out byte[] signatureBytes))
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "malformed_jwt");
        }

        OidcJwtHeader? header;
        try
        {
            header = JsonSerializer.Deserialize(headerBytes, OidcJsonContext.Default.OidcJwtHeader);
        }
        catch (JsonException)
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "malformed_header");
        }

        if (header is null
            || !string.Equals(header.Alg, "RS256", StringComparison.Ordinal)
            || header.Jwk is not null
            || header.Jku is not null
            || header.X5u is not null
            || string.IsNullOrWhiteSpace(header.Kid))
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "unsupported_header");
        }

        RSAParameters? keyParams;
        try
        {
            keyParams = await _jwksProvider.GetRsaKeyAsync(request.Provider, header.Kid, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.ProviderUnavailable, "jwks_unreachable");
        }

        if (keyParams is null)
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "unknown_kid");
        }

        byte[] signedInput = Encoding.ASCII.GetBytes(string.Concat(parts[0], ".", parts[1]));
        using RSA rsa = RSA.Create();
        try
        {
            rsa.ImportParameters(keyParams.Value);
            if (!rsa.VerifyData(signedInput, signatureBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            {
                return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "invalid_signature");
            }
        }
        catch (CryptographicException)
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "invalid_signature");
        }

        OidcJwtPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize(payloadBytes, OidcJsonContext.Default.OidcJwtPayload);
        }
        catch (JsonException)
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "malformed_payload");
        }

        if (payload is null || payload.Exp is null || payload.Iat is null)
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "missing_required_claims");
        }

        long nowUnix = _timeProvider.GetUtcNow().ToUnixTimeSeconds();
        if (payload.Exp.Value <= nowUnix - ClockSkewSeconds
            || payload.Iat.Value > nowUnix + ClockSkewSeconds
            || (payload.Nbf is { } nbf && nbf > nowUnix + ClockSkewSeconds)
            || (nowUnix - payload.Iat.Value) > MaxTokenAgeSeconds)
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "token_lifetime_invalid");
        }

        IReadOnlyList<string> allowedClientIds = request.Provider == IdentityProviderKind.Google
            ? _options.GoogleClientIds
            : _options.EntraClientIds;

        if (!IsAudienceAllowed(payload.Aud, payload.Azp, allowedClientIds))
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "invalid_audience");
        }

        if (string.IsNullOrWhiteSpace(payload.Nonce) || !MatchesAnyNonce(payload.Nonce, request.AllowedNonces))
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.NonceMismatch, "nonce_mismatch");
        }

        return request.Provider == IdentityProviderKind.Google
            ? ValidateGoogleClaims(payload)
            : ValidateEntraClaims(payload);
    }

    private static OidcVerificationOutcome ValidateGoogleClaims(OidcJwtPayload payload)
    {
        if (!string.Equals(payload.Iss, "https://accounts.google.com", StringComparison.Ordinal)
            && !string.Equals(payload.Iss, "accounts.google.com", StringComparison.Ordinal))
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "invalid_google_issuer");
        }

        if (string.IsNullOrWhiteSpace(payload.Sub))
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "missing_sub");
        }

        bool emailVerified = payload.EmailVerified is { ValueKind: JsonValueKind.True }
            || (payload.EmailVerified is { ValueKind: JsonValueKind.String } strElem
                && string.Equals(strElem.GetString(), "true", StringComparison.OrdinalIgnoreCase));

        _ = EmailAddressNormalizer.TryNormalize(payload.Email, out string normalizedEmail);

        return OidcVerificationOutcome.Success(new VerifiedOidcClaims
        {
            Provider = IdentityProviderKind.Google,
            IssuerKey = "google",
            Subject = payload.Sub,
            EmailNormalized = string.IsNullOrEmpty(normalizedEmail) ? null : normalizedEmail,
            EmailVerified = emailVerified,
            GoogleHostedDomain = string.IsNullOrWhiteSpace(payload.Hd) ? null : payload.Hd.Trim().ToLowerInvariant(),
            DisplayName = string.IsNullOrWhiteSpace(payload.Name) ? null : payload.Name.Trim(),
            Nonce = payload.Nonce!,
        });
    }

    private static OidcVerificationOutcome ValidateEntraClaims(OidcJwtPayload payload)
    {
        if (!string.Equals(payload.Ver, "2.0", StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(payload.Tid)
            || string.IsNullOrWhiteSpace(payload.Oid))
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "invalid_entra_claims");
        }

        string expectedIssuer = string.Concat("https://login.microsoftonline.com/", payload.Tid, "/v2.0");
        if (!string.Equals(payload.Iss, expectedIssuer, StringComparison.Ordinal))
        {
            return OidcVerificationOutcome.Fail(OidcVerificationStatus.InvalidToken, "invalid_entra_issuer");
        }

        _ = EmailAddressNormalizer.TryNormalize(payload.Email, out string normalizedEmail);

        return OidcVerificationOutcome.Success(new VerifiedOidcClaims
        {
            Provider = IdentityProviderKind.MicrosoftEntra,
            IssuerKey = payload.Tid,
            Subject = payload.Oid,
            EmailNormalized = string.IsNullOrEmpty(normalizedEmail) ? null : normalizedEmail,
            EmailVerified = true,
            EntraTenantId = payload.Tid,
            DisplayName = string.IsNullOrWhiteSpace(payload.Name) ? null : payload.Name.Trim(),
            Nonce = payload.Nonce!,
        });
    }

    private static bool IsAudienceAllowed(JsonElement? aud, string? azp, IReadOnlyList<string> allowedClientIds)
    {
        if (aud is null || allowedClientIds.Count == 0)
        {
            return false;
        }

        if (aud.Value.ValueKind == JsonValueKind.String)
        {
            string? value = aud.Value.GetString();
            return !string.IsNullOrWhiteSpace(value) && ContainsOrdinal(allowedClientIds, value);
        }

        if (aud.Value.ValueKind == JsonValueKind.Array)
        {
            int count = 0;
            bool anyMatch = false;
            foreach (JsonElement item in aud.Value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                {
                    return false;
                }

                count++;
                string? value = item.GetString();
                if (!string.IsNullOrWhiteSpace(value) && ContainsOrdinal(allowedClientIds, value))
                {
                    anyMatch = true;
                }
            }

            if (!anyMatch)
            {
                return false;
            }

            return count <= 1 || (!string.IsNullOrWhiteSpace(azp) && ContainsOrdinal(allowedClientIds, azp));
        }

        return false;
    }

    private static bool ContainsOrdinal(IReadOnlyList<string> list, string candidate)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], candidate, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesAnyNonce(string actualNonce, IReadOnlyList<string> allowedNonces)
    {
        byte[] actualBytes = Encoding.UTF8.GetBytes(actualNonce);
        bool matched = false;

        for (int i = 0; i < allowedNonces.Count; i++)
        {
            byte[] expectedBytes = Encoding.UTF8.GetBytes(allowedNonces[i]);
            if (actualBytes.Length == expectedBytes.Length
                && CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes))
            {
                matched = true;
            }
        }

        return matched;
    }
}
