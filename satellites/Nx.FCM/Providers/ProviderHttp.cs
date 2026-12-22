// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Nx.Domain.Push;

namespace Nx.FCM.Providers;

/// <summary>Shared HTTP helpers for provider senders.</summary>
internal static class ProviderHttp
{
    /// <summary>Creates the one <see cref="SocketsHttpHandler"/>-backed client a provider reuses.</summary>
    public static HttpClient CreateClient(bool http2 = false)
    {
#pragma warning disable CA2000 // Ownership transfers to HttpClient (disposeHandler: true).
        SocketsHttpHandler handler = new()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };

#pragma warning restore CA2000
        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(30),
            DefaultRequestVersion = http2 ? HttpVersion.Version20 : HttpVersion.Version11,
            DefaultVersionPolicy = http2 ? HttpVersionPolicy.RequestVersionOrHigher : HttpVersionPolicy.RequestVersionOrLower,
        };
    }

    /// <summary>First 8 hex characters of SHA-256(token) — the only token form allowed in logs.</summary>
    public static string Fingerprint(string token)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)))[..8];

    /// <summary>Maps a status to a retry result when it is transient (429, 5xx); otherwise <see langword="null"/>.</summary>
    public static PushSendResult? TransientOrNull(HttpResponseMessage response)
    {
        int status = (int)response.StatusCode;
        if (status != 429 && status < 500)
        {
            return null;
        }

        return new PushSendResult(PushDeviceOutcome.Retry, status, $"http_{status}", RetryAfter(response.Headers.RetryAfter));
    }

    private static TimeSpan? RetryAfter(RetryConditionHeaderValue? header)
    {
        if (header?.Delta is { } delta && delta > TimeSpan.Zero)
        {
            return delta;
        }

        if (header?.Date is { } date)
        {
            TimeSpan wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : null;
        }

        return null;
    }
}
