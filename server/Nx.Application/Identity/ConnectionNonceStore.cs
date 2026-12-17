// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Security.Cryptography;
using Nx.Abstractions.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Manages short-lived, single-use OIDC nonces and failed-attempt throttling bound to each Nalix connection key.
/// </summary>
public sealed class ConnectionNonceStore : IConnectionNonceStore
{
    /// <summary>Maximum number of concurrent outstanding nonces permitted per connection.</summary>
    public const int MaxActiveNoncesPerConnection = 3;

    /// <summary>Maximum number of failed OIDC sign-in completions before disconnecting.</summary>
    public const int MaxFailedAttemptsPerConnection = 5;

    /// <summary>Default lifetime of a minted OIDC nonce.</summary>
    public static readonly TimeSpan NonceTtl = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<ulong, ConnectionBucket> _buckets = new();

    /// <summary>Initializes a new <see cref="ConnectionNonceStore"/>.</summary>
    public ConnectionNonceStore(TimeProvider? timeProvider = null)
        => _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Attempts to mint and bind a new single-use nonce to <paramref name="connectionKey"/>.
    /// Returns <see langword="false"/> if the connection already holds <see cref="MaxActiveNoncesPerConnection"/> active nonces.
    /// </summary>
    public bool TryIssueNonce(ulong connectionKey, out string nonce, out DateTimeOffset expiresAtUtc)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        ConnectionBucket bucket = _buckets.GetOrAdd(connectionKey, static _ => new ConnectionBucket());

        lock (bucket.SyncRoot)
        {
            PruneExpired(bucket, now);
            if (bucket.Nonces.Count >= MaxActiveNoncesPerConnection)
            {
                nonce = string.Empty;
                expiresAtUtc = default;
                return false;
            }

            Span<byte> bytes = stackalloc byte[24];
            RandomNumberGenerator.Fill(bytes);
            nonce = Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

            expiresAtUtc = now + NonceTtl;
            bucket.Nonces[nonce] = expiresAtUtc;
            return true;
        }
    }

    /// <summary>
    /// Returns a snapshot of non-expired nonces currently bound to <paramref name="connectionKey"/>.
    /// </summary>
    public IReadOnlyList<string> GetActiveNonces(ulong connectionKey)
    {
        if (!_buckets.TryGetValue(connectionKey, out ConnectionBucket? bucket))
        {
            return [];
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (bucket.SyncRoot)
        {
            PruneExpired(bucket, now);
            return bucket.Nonces.Count == 0 ? [] : [.. bucket.Nonces.Keys];
        }
    }

    /// <summary>
    /// Atomically consumes <paramref name="nonce"/> if it is active and bound to <paramref name="connectionKey"/>.
    /// </summary>
    public bool TryConsumeNonce(ulong connectionKey, string? nonce)
    {
        if (string.IsNullOrWhiteSpace(nonce) || !_buckets.TryGetValue(connectionKey, out ConnectionBucket? bucket))
        {
            return false;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (bucket.SyncRoot)
        {
            PruneExpired(bucket, now);
            if (!bucket.Nonces.Remove(nonce, out DateTimeOffset expiresAt))
            {
                return false;
            }

            return expiresAt > now;
        }
    }

    /// <summary>
    /// Increments failed completion count for <paramref name="connectionKey"/> and returns
    /// <see langword="true"/> when the caller must be disconnected.
    /// </summary>
    public bool RecordFailedAttempt(ulong connectionKey)
    {
        ConnectionBucket bucket = _buckets.GetOrAdd(connectionKey, static _ => new ConnectionBucket());
        lock (bucket.SyncRoot)
        {
            bucket.FailedAttempts++;
            return bucket.FailedAttempts >= MaxFailedAttemptsPerConnection;
        }
    }

    /// <summary>Removes all state associated with a disconnected <paramref name="connectionKey"/>.</summary>
    public void ClearConnection(ulong connectionKey) => _ = _buckets.TryRemove(connectionKey, out _);

    private static void PruneExpired(ConnectionBucket bucket, DateTimeOffset now)
    {
        if (bucket.Nonces.Count == 0)
        {
            return;
        }

        List<string>? expired = null;
        foreach (KeyValuePair<string, DateTimeOffset> entry in bucket.Nonces)
        {
            if (entry.Value <= now)
            {
                expired ??= [];
                expired.Add(entry.Key);
            }
        }

        if (expired is not null)
        {
            for (int i = 0; i < expired.Count; i++)
            {
                _ = bucket.Nonces.Remove(expired[i]);
            }
        }
    }

    private sealed class ConnectionBucket
    {
        public object SyncRoot { get; } = new();

        public Dictionary<string, DateTimeOffset> Nonces { get; } = new(StringComparer.Ordinal);

        public int FailedAttempts { get; set; }
    }
}
