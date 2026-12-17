// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Oidc;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Oidc;

/// <summary>
/// HTTP JWKS provider honoring <c>Cache-Control</c> (1 h floor, 24 h ceiling) and rate-limiting unknown-<c>kid</c>
/// refreshes to at most once every 5 minutes per provider.
/// </summary>
public sealed class HttpJwksProvider : IJwksProvider, IDisposable
{
    private static readonly TimeSpan s_minCacheTtl = TimeSpan.FromHours(1);
    private static readonly TimeSpan s_maxCacheTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan s_unknownKidRefreshCooldown = TimeSpan.FromMinutes(5);

    private readonly HttpClient _httpClient;
    private readonly OidcVerifierOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<IdentityProviderKind, CachedKeySet> _cache = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    /// <summary>Initializes a new <see cref="HttpJwksProvider"/>.</summary>
    public HttpJwksProvider(
        HttpClient httpClient,
        OidcVerifierOptions options,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);
        _httpClient = httpClient;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<RSAParameters?> GetRsaKeyAsync(IdentityProviderKind provider, string kid, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(kid))
        {
            return null;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (_cache.TryGetValue(provider, out CachedKeySet? cached) && cached.ExpiresAt > now)
        {
            if (cached.Keys.TryGetValue(kid, out RSAParameters found))
            {
                return found;
            }

            if (now - cached.LastFetchedAt < s_unknownKidRefreshCooldown)
            {
                return null;
            }
        }

        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            now = _timeProvider.GetUtcNow();
            if (_cache.TryGetValue(provider, out cached) && cached.ExpiresAt > now)
            {
                if (cached.Keys.TryGetValue(kid, out RSAParameters found))
                {
                    return found;
                }

                if (now - cached.LastFetchedAt < s_unknownKidRefreshCooldown)
                {
                    return null;
                }
            }

            CachedKeySet? refreshed = await this.FetchJwksAsync(provider, now, ct).ConfigureAwait(false);
            if (refreshed is null)
            {
                return null;
            }

            _cache[provider] = refreshed;
            return refreshed.Keys.TryGetValue(kid, out RSAParameters key) ? key : null;
        }
        finally
        {
            _ = _refreshGate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _refreshGate.Dispose();

    private async Task<CachedKeySet?> FetchJwksAsync(IdentityProviderKind provider, DateTimeOffset now, CancellationToken ct)
    {
        Uri endpoint = provider == IdentityProviderKind.Google ? _options.GoogleJwksUri : _options.EntraJwksUri;
        using HttpResponseMessage response = await _httpClient.GetAsync(endpoint, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        byte[] payload = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        OidcJwkSet? jwks = JsonSerializer.Deserialize(payload, OidcJsonContext.Default.OidcJwkSet);
        if (jwks?.Keys is null)
        {
            return null;
        }

        Dictionary<string, RSAParameters> keys = new(StringComparer.Ordinal);
        for (int i = 0; i < jwks.Keys.Count; i++)
        {
            OidcJwkKey jwk = jwks.Keys[i];
            if (!string.Equals(jwk.Kty, "RSA", StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(jwk.Kid)
                || string.IsNullOrWhiteSpace(jwk.N)
                || string.IsNullOrWhiteSpace(jwk.E))
            {
                continue;
            }

            if (TryDecodeBase64Url(jwk.N, out byte[] modulus) && TryDecodeBase64Url(jwk.E, out byte[] exponent))
            {
                keys[jwk.Kid] = new RSAParameters
                {
                    Modulus = modulus,
                    Exponent = exponent,
                };
            }
        }

        TimeSpan ttl = s_minCacheTtl;
        if (response.Headers.CacheControl?.MaxAge is { } maxAge)
        {
            ttl = maxAge < s_minCacheTtl ? s_minCacheTtl : (maxAge > s_maxCacheTtl ? s_maxCacheTtl : maxAge);
        }

        return new CachedKeySet(keys, now, now + ttl);
    }

    internal static bool TryDecodeBase64Url(string input, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string padded = input.Replace('-', '+').Replace('_', '/');
        int mod = padded.Length % 4;
        if (mod == 2)
        {
            padded += "==";
        }
        else if (mod == 3)
        {
            padded += "=";
        }
        else if (mod == 1)
        {
            return false;
        }

        try
        {
            bytes = Convert.FromBase64String(padded);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private sealed record CachedKeySet(
        Dictionary<string, RSAParameters> Keys,
        DateTimeOffset LastFetchedAt,
        DateTimeOffset ExpiresAt);
}
