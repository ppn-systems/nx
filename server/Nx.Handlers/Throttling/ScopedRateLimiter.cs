// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Threading;
using Nalix.Abstractions.Networking;

namespace Nx.Handlers.Throttling;

/// <summary>
/// Two-tier packet limiter. Tier 1 is per connection and opcode at the handler's own limits (lockout on repeated violations);
/// tier 2 is per client address and opcode at <see cref="RateLimitSettings.AddressFactor"/> times those limits (throttle only, never a lockout).
/// Keys are the server-side connection id and the proxy-resolved address, never packet content.
/// </summary>
internal sealed class ScopedRateLimiter(RateLimitSettings settings, TimeProvider time)
{
    private const ushort FrameworkSlot = ushort.MaxValue;
    private static readonly TimeSpan s_directiveCooldown = TimeSpan.FromSeconds(1);

    private readonly RateLimitSettings _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));
    private readonly ConcurrentDictionary<ulong, Scope> _connections = new();
    private readonly ConcurrentDictionary<string, Scope> _addresses = new(StringComparer.Ordinal);
    private long _evaluations;
    private int _sweeping;

    internal int TrackedConnectionCount => this._connections.Count;

    internal int TrackedAddressCount => this._addresses.Count;

    public RateLimitVerdict EvaluateAttributed(ulong connectionId, INetworkEndpoint endpoint, ushort opCode, int requestsPerSecond, double burst)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (requestsPerSecond <= 0 || burst < 1.0 || opCode == FrameworkSlot)
        {
            return this.EvaluateUnattributed(connectionId, endpoint);
        }

        return this.Evaluate(connectionId, endpoint, opCode, requestsPerSecond, burst);
    }

    public RateLimitVerdict EvaluateUnattributed(ulong connectionId, INetworkEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return this.Evaluate(connectionId, endpoint, FrameworkSlot, this._settings.FrameworkRequestsPerSecond, this._settings.FrameworkBurst);
    }

    /// <summary>True at most once per second per connection, mirroring Nalix's directive cooldown.</summary>
    public bool TryAcquireDirective(ulong connectionId)
    {
        if (!this._connections.TryGetValue(connectionId, out Scope? scope))
        {
            return false;
        }

        long now = this._time.GetTimestamp();
        long last = Interlocked.Read(ref scope.LastDirectiveTimestamp);
        if (last != 0 && this._time.GetElapsedTime(last, now) < s_directiveCooldown)
        {
            return false;
        }

        return Interlocked.CompareExchange(ref scope.LastDirectiveTimestamp, now, last) == last;
    }

    private RateLimitVerdict Evaluate(ulong connectionId, INetworkEndpoint endpoint, ushort slot, int requestsPerSecond, double burst)
    {
        this.MaybeSweep();

        if (!this._connections.TryGetValue(connectionId, out Scope? connection))
        {
            connection = this._connections.GetOrAdd(connectionId, static (_, s) => new Scope(s.Time, s.Address), (Time: this._time, Address: endpoint.Address ?? string.Empty));
        }

        TokenBucket connectionBucket = connection.Get(slot, this._time, burst, requestsPerSecond);
        if (!connectionBucket.TryTake(this._time, allowLockout: true, this._settings, out int retryAfterMs))
        {
            return new RateLimitVerdict(false, RateLimitScope.Connection, retryAfterMs);
        }

        string address = connection.Address;
        if (!this._addresses.TryGetValue(address, out Scope? aggregate))
        {
            aggregate = this._addresses.GetOrAdd(address, static (_, s) => new Scope(s, string.Empty), this._time);
        }

        int factor = this._settings.AddressFactor;
        TokenBucket addressBucket = aggregate.Get(slot, this._time, burst * factor, requestsPerSecond * (double)factor);
        return addressBucket.TryTake(this._time, allowLockout: false, this._settings, out retryAfterMs)
            ? RateLimitVerdict.Allow
            : new RateLimitVerdict(false, RateLimitScope.Address, retryAfterMs);
    }

    private void MaybeSweep()
    {
        if (Interlocked.Increment(ref this._evaluations) % this._settings.SweepEveryEvaluations != 0
            || Interlocked.CompareExchange(ref this._sweeping, 1, 0) != 0)
        {
            return;
        }

        try
        {
            long now = this._time.GetTimestamp();
            foreach (System.Collections.Generic.KeyValuePair<ulong, Scope> entry in this._connections)
            {
                if (this._time.GetElapsedTime(entry.Value.NewestTouch(), now) > this._settings.IdleEviction)
                {
                    _ = this._connections.TryRemove(entry.Key, out _);
                }
            }

            foreach (System.Collections.Generic.KeyValuePair<string, Scope> entry in this._addresses)
            {
                if (this._time.GetElapsedTime(entry.Value.NewestTouch(), now) > this._settings.IdleEviction)
                {
                    _ = this._addresses.TryRemove(entry.Key, out _);
                }
            }
        }
        finally
        {
            _ = Interlocked.Exchange(ref this._sweeping, 0);
        }
    }

    /// <summary>Buckets for one connection or one address: one per opcode (framework packets share <see cref="FrameworkSlot"/>).</summary>
    private sealed class Scope(TimeProvider time, string address)
    {
        private readonly ConcurrentDictionary<ushort, TokenBucket> _buckets = new();
        private readonly long _created = time.GetTimestamp();
        internal long LastDirectiveTimestamp;

        public string Address { get; } = address;

        public TokenBucket Get(ushort slot, TimeProvider clock, double capacity, double refillPerSecond)
        {
            if (this._buckets.TryGetValue(slot, out TokenBucket? bucket))
            {
                return bucket;
            }

            return this._buckets.GetOrAdd(slot, static (_, s) => new TokenBucket(s.Clock, s.Capacity, s.Refill), (Clock: clock, Capacity: capacity, Refill: refillPerSecond));
        }

        public long NewestTouch()
        {
            long newest = this._created;
            foreach (TokenBucket bucket in this._buckets.Values)
            {
                newest = Math.Max(newest, bucket.LastTouchTimestamp);
            }

            return newest;
        }
    }
}
