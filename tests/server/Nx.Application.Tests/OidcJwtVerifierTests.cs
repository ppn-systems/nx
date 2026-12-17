// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Oidc;
using Nx.Domain.Identity;
using Nx.Infrastructure.Oidc;
using Xunit;

namespace Nx.Application.Tests;

public sealed class OidcJwtVerifierTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task VerifyAsync_ValidGoogleRs256Token_ReturnsVerifiedClaims()
    {
        using RSA rsa = RSA.Create(2048);
        FakeTimeProvider time = new(s_now);
        StubJwksProvider jwks = new("kid-g1", rsa.ExportParameters(includePrivateParameters: false));
        OidcVerifierOptions options = new() { GoogleClientIds = ["google-client-1"] };
        OidcJwtVerifier verifier = new(jwks, options, timeProvider: time);

        string jwt = SignJwt(
            rsa,
            new Dictionary<string, object> { ["alg"] = "RS256", ["kid"] = "kid-g1", ["typ"] = "JWT" },
            new Dictionary<string, object>
            {
                ["iss"] = "https://accounts.google.com",
                ["sub"] = "g-sub-123",
                ["aud"] = "google-client-1",
                ["exp"] = s_now.AddMinutes(5).ToUnixTimeSeconds(),
                ["iat"] = s_now.AddMinutes(-1).ToUnixTimeSeconds(),
                ["nonce"] = "nonce-abc",
                ["email"] = "Teacher@School.edu.vn",
                ["email_verified"] = true,
                ["hd"] = "school.edu.vn",
                ["name"] = "Co Giao A",
            });

        OidcVerificationOutcome outcome = await verifier.VerifyAsync(new OidcVerificationRequest
        {
            Provider = IdentityProviderKind.Google,
            AllowedNonces = ["nonce-abc"],
            IdToken = jwt,
        });

        Assert.Equal(OidcVerificationStatus.Verified, outcome.Status);
        Assert.NotNull(outcome.Claims);
        Assert.Equal("google", outcome.Claims.IssuerKey);
        Assert.Equal("g-sub-123", outcome.Claims.Subject);
        Assert.Equal("teacher@school.edu.vn", outcome.Claims.EmailNormalized);
        Assert.Equal("school.edu.vn", outcome.Claims.GoogleHostedDomain);
        Assert.True(outcome.Claims.EmailVerified);
    }

    [Fact]
    public async Task VerifyAsync_ValidEntraRs256Token_ReturnsVerifiedClaims()
    {
        using RSA rsa = RSA.Create(2048);
        FakeTimeProvider time = new(s_now);
        StubJwksProvider jwks = new("kid-e1", rsa.ExportParameters(includePrivateParameters: false));
        OidcVerifierOptions options = new() { EntraClientIds = ["entra-client-1"] };
        OidcJwtVerifier verifier = new(jwks, options, timeProvider: time);

        string tenantId = "11111111-2222-3333-4444-555555555555";
        string jwt = SignJwt(
            rsa,
            new Dictionary<string, object> { ["alg"] = "RS256", ["kid"] = "kid-e1" },
            new Dictionary<string, object>
            {
                ["iss"] = $"https://login.microsoftonline.com/{tenantId}/v2.0",
                ["ver"] = "2.0",
                ["tid"] = tenantId,
                ["oid"] = "oid-user-99",
                ["sub"] = "pairwise-sub",
                ["aud"] = "entra-client-1",
                ["exp"] = s_now.AddMinutes(5).ToUnixTimeSeconds(),
                ["iat"] = s_now.AddMinutes(-1).ToUnixTimeSeconds(),
                ["nonce"] = "nonce-entra",
                ["email"] = "admin@contoso.com",
            });

        OidcVerificationOutcome outcome = await verifier.VerifyAsync(new OidcVerificationRequest
        {
            Provider = IdentityProviderKind.MicrosoftEntra,
            AllowedNonces = ["nonce-entra"],
            IdToken = jwt,
        });

        Assert.Equal(OidcVerificationStatus.Verified, outcome.Status);
        Assert.NotNull(outcome.Claims);
        Assert.Equal(tenantId, outcome.Claims.IssuerKey);
        Assert.Equal("oid-user-99", outcome.Claims.Subject);
        Assert.Equal(tenantId, outcome.Claims.EntraTenantId);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("HS256")]
    public async Task VerifyAsync_DisallowedAlgorithm_ReturnsInvalidToken(string alg)
    {
        using RSA rsa = RSA.Create(2048);
        FakeTimeProvider time = new(s_now);
        StubJwksProvider jwks = new("kid-1", rsa.ExportParameters(includePrivateParameters: false));
        OidcJwtVerifier verifier = new(jwks, new OidcVerifierOptions { GoogleClientIds = ["cid"] }, timeProvider: time);

        string jwt = SignJwt(
            rsa,
            new Dictionary<string, object> { ["alg"] = alg, ["kid"] = "kid-1" },
            new Dictionary<string, object>
            {
                ["iss"] = "https://accounts.google.com",
                ["sub"] = "sub-1",
                ["aud"] = "cid",
                ["exp"] = s_now.AddMinutes(5).ToUnixTimeSeconds(),
                ["iat"] = s_now.ToUnixTimeSeconds(),
                ["nonce"] = "n1",
            });

        OidcVerificationOutcome outcome = await verifier.VerifyAsync(new OidcVerificationRequest
        {
            Provider = IdentityProviderKind.Google,
            AllowedNonces = ["n1"],
            IdToken = jwt,
        });

        Assert.Equal(OidcVerificationStatus.InvalidToken, outcome.Status);
    }

    [Fact]
    public async Task VerifyAsync_EmbeddedJwkHeaderOrWrongNonceOrEntraIssuerMismatch_Rejected()
    {
        using RSA rsa = RSA.Create(2048);
        FakeTimeProvider time = new(s_now);
        StubJwksProvider jwks = new("kid-1", rsa.ExportParameters(includePrivateParameters: false));
        OidcVerifierOptions options = new()
        {
            GoogleClientIds = ["cid"],
            EntraClientIds = ["cid"],
        };
        OidcJwtVerifier verifier = new(jwks, options, timeProvider: time);

        string jwkHeaderJwt = SignJwt(
            rsa,
            new Dictionary<string, object>
            {
                ["alg"] = "RS256",
                ["kid"] = "kid-1",
                ["jwk"] = new Dictionary<string, string> { ["kty"] = "RSA" },
            },
            new Dictionary<string, object>
            {
                ["iss"] = "https://accounts.google.com",
                ["sub"] = "s1",
                ["aud"] = "cid",
                ["exp"] = s_now.AddMinutes(5).ToUnixTimeSeconds(),
                ["iat"] = s_now.ToUnixTimeSeconds(),
                ["nonce"] = "n1",
            });

        OidcVerificationOutcome jwkRes = await verifier.VerifyAsync(new OidcVerificationRequest
        {
            Provider = IdentityProviderKind.Google,
            AllowedNonces = ["n1"],
            IdToken = jwkHeaderJwt,
        });
        Assert.Equal(OidcVerificationStatus.InvalidToken, jwkRes.Status);

        string wrongNonceJwt = SignJwt(
            rsa,
            new Dictionary<string, object> { ["alg"] = "RS256", ["kid"] = "kid-1" },
            new Dictionary<string, object>
            {
                ["iss"] = "https://accounts.google.com",
                ["sub"] = "s1",
                ["aud"] = "cid",
                ["exp"] = s_now.AddMinutes(5).ToUnixTimeSeconds(),
                ["iat"] = s_now.ToUnixTimeSeconds(),
                ["nonce"] = "wrong",
            });

        OidcVerificationOutcome nonceRes = await verifier.VerifyAsync(new OidcVerificationRequest
        {
            Provider = IdentityProviderKind.Google,
            AllowedNonces = ["expected"],
            IdToken = wrongNonceJwt,
        });
        Assert.Equal(OidcVerificationStatus.NonceMismatch, nonceRes.Status);

        string entraMismatchJwt = SignJwt(
            rsa,
            new Dictionary<string, object> { ["alg"] = "RS256", ["kid"] = "kid-1" },
            new Dictionary<string, object>
            {
                ["iss"] = "https://login.microsoftonline.com/other-tenant/v2.0",
                ["ver"] = "2.0",
                ["tid"] = "real-tenant",
                ["oid"] = "oid-1",
                ["aud"] = "cid",
                ["exp"] = s_now.AddMinutes(5).ToUnixTimeSeconds(),
                ["iat"] = s_now.ToUnixTimeSeconds(),
                ["nonce"] = "n1",
            });

        OidcVerificationOutcome entraRes = await verifier.VerifyAsync(new OidcVerificationRequest
        {
            Provider = IdentityProviderKind.MicrosoftEntra,
            AllowedNonces = ["n1"],
            IdToken = entraMismatchJwt,
        });
        Assert.Equal(OidcVerificationStatus.InvalidToken, entraRes.Status);
    }

    [Fact]
    public async Task VerifyAsync_ExpiredOrTooOldToken_ReturnsInvalidToken()
    {
        using RSA rsa = RSA.Create(2048);
        FakeTimeProvider time = new(s_now);
        StubJwksProvider jwks = new("kid-1", rsa.ExportParameters(includePrivateParameters: false));
        OidcJwtVerifier verifier = new(jwks, new OidcVerifierOptions { GoogleClientIds = ["cid"] }, timeProvider: time);

        string expiredJwt = SignJwt(
            rsa,
            new Dictionary<string, object> { ["alg"] = "RS256", ["kid"] = "kid-1" },
            new Dictionary<string, object>
            {
                ["iss"] = "https://accounts.google.com",
                ["sub"] = "s1",
                ["aud"] = "cid",
                ["exp"] = s_now.AddMinutes(-10).ToUnixTimeSeconds(),
                ["iat"] = s_now.AddMinutes(-15).ToUnixTimeSeconds(),
                ["nonce"] = "n1",
            });

        OidcVerificationOutcome expiredOutcome = await verifier.VerifyAsync(new OidcVerificationRequest
        {
            Provider = IdentityProviderKind.Google,
            AllowedNonces = ["n1"],
            IdToken = expiredJwt,
        });
        Assert.Equal(OidcVerificationStatus.InvalidToken, expiredOutcome.Status);

        string tooOldIatJwt = SignJwt(
            rsa,
            new Dictionary<string, object> { ["alg"] = "RS256", ["kid"] = "kid-1" },
            new Dictionary<string, object>
            {
                ["iss"] = "https://accounts.google.com",
                ["sub"] = "s1",
                ["aud"] = "cid",
                ["exp"] = s_now.AddMinutes(10).ToUnixTimeSeconds(),
                ["iat"] = s_now.AddMinutes(-11).ToUnixTimeSeconds(),
                ["nonce"] = "n1",
            });

        OidcVerificationOutcome oldOutcome = await verifier.VerifyAsync(new OidcVerificationRequest
        {
            Provider = IdentityProviderKind.Google,
            AllowedNonces = ["n1"],
            IdToken = tooOldIatJwt,
        });
        Assert.Equal(OidcVerificationStatus.InvalidToken, oldOutcome.Status);
    }

    [Fact]
    public async Task HttpJwksProvider_UnknownKidRefresh_IsRateLimitedToFiveMinutes()
    {
        using RSA rsa = RSA.Create(2048);
        RSAParameters pub = rsa.ExportParameters(includePrivateParameters: false);
        string jwksJson = JsonSerializer.Serialize(new
        {
            keys = new[]
            {
                new
                {
                    kty = "RSA",
                    kid = "kid-a",
                    n = Base64UrlEncode(pub.Modulus!),
                    e = Base64UrlEncode(pub.Exponent!),
                },
            },
        });

        int fetchCount = 0;
        using StubHttpHandler handler = new(() =>
        {
            _ = Interlocked.Increment(ref fetchCount);
            HttpResponseMessage msg = new(HttpStatusCode.OK)
            {
                Content = new StringContent(jwksJson, Encoding.UTF8, "application/json"),
            };
            msg.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromHours(2) };
            return msg;
        });

        using HttpClient http = new(handler);
        FakeTimeProvider time = new(s_now);
        using HttpJwksProvider provider = new(http, new OidcVerifierOptions(), time);

        _ = Assert.NotNull(await provider.GetRsaKeyAsync(IdentityProviderKind.Google, "kid-a"));
        Assert.Equal(1, fetchCount);

        // Unknown kid within 5-minute cooldown does NOT refetch.
        Assert.Null(await provider.GetRsaKeyAsync(IdentityProviderKind.Google, "kid-unknown"));
        Assert.Equal(1, fetchCount);

        // After 5 minutes, unknown kid triggers a refresh.
        time.Advance(TimeSpan.FromMinutes(6));
        Assert.Null(await provider.GetRsaKeyAsync(IdentityProviderKind.Google, "kid-unknown"));
        Assert.Equal(2, fetchCount);
    }

    private static string SignJwt(
        RSA rsa,
        Dictionary<string, object> header,
        Dictionary<string, object> payload)
    {
        string h = Base64UrlEncode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(header)));
        string p = Base64UrlEncode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)));
        string signingInput = string.Concat(h, ".", p);
        byte[] sig = rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return string.Concat(signingInput, ".", Base64UrlEncode(sig));
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class StubJwksProvider(string kid, RSAParameters parameters) : IJwksProvider
    {
        public Task<RSAParameters?> GetRsaKeyAsync(IdentityProviderKind provider, string requestedKid, CancellationToken ct = default)
        {
            _ = provider;
            _ = ct;
            return Task.FromResult<RSAParameters?>(string.Equals(requestedKid, kid, StringComparison.Ordinal) ? parameters : null);
        }
    }

    private sealed class StubHttpHandler(Func<HttpResponseMessage> factory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(factory());
    }
}
