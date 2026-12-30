// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Nalix.Hosting;
using Nalix.Network.Options;
using Nalix.Runtime.Options;

namespace Nx.Host.Configuration;

/// <summary>
/// Throttling: per-address connection quotas, plus per-connection token buckets (<see cref="RateLimitPartition.Connection"/>) with a soft-only per-address aggregate. Rate-limit numbers are per connection, so an office behind one NAT address does not share a bucket.
/// </summary>
internal sealed class ThrottlingOptions
{
    internal const string MaxConnectionsPerIpVariable = "NX_MAX_CONNECTIONS_PER_IP";
    internal const string ConnectAttemptsVariable = "NX_CONNECT_ATTEMPTS_PER_IP_WINDOW";
    internal const string RateLimitCapacityVariable = "NX_RATE_LIMIT_CAPACITY";
    internal const string RateLimitRefillVariable = "NX_RATE_LIMIT_REFILL_PER_SECOND";
    internal const string RateLimitAggregateMultiplierVariable = "NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER";

    public int MaxConnectionsPerIp { get; init; } = 600;

    public int ConnectAttemptsPerWindow { get; init; } = 1500;

    public int RateLimitCapacity { get; init; } = 64;

    public int RateLimitRefillPerSecond { get; init; } = 32;

    public int RateLimitAggregateMultiplier { get; init; } = 100;

    /// <summary>Parses the five environment values; empty means default, and errors name the variable only, never the value.</summary>
    internal static ThrottlingOptions Parse(string? perIp, string? window, string? capacity, string? refill, string? aggregateMultiplier)
        => new()
        {
            MaxConnectionsPerIp = ParseInt(perIp, MaxConnectionsPerIpVariable, 600, 1, 10_000),
            ConnectAttemptsPerWindow = ParseInt(window, ConnectAttemptsVariable, 1500, 1, 1_000_000),
            RateLimitCapacity = ParseInt(capacity, RateLimitCapacityVariable, 64, 1, 1_000_000),
            RateLimitRefillPerSecond = ParseInt(refill, RateLimitRefillVariable, 32, 1, 100_000),
            RateLimitAggregateMultiplier = ParseInt(aggregateMultiplier, RateLimitAggregateMultiplierVariable, 100, 0, 10_000),
        };

    private static int ParseInt(string? raw, string variable, int fallback, int min, int max)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
        {
            throw new InvalidOperationException($"{variable} must be an integer from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}.");
        }

        return value;
    }

    /// <summary>Sets every connection-quota field explicitly: Nalix option instances are process-wide, so a host must not inherit a previous host's values.</summary>
    internal INetworkApplicationBuilder Apply(INetworkApplicationBuilder builder, int maxConnections)
    {
        int perIp = this.MaxConnectionsPerIp;
        int window = this.ConnectAttemptsPerWindow;
        int capacity = this.RateLimitCapacity;
        int refill = this.RateLimitRefillPerSecond;
        int aggregate = this.RateLimitAggregateMultiplier;
        int trackedEndpoints = TrackedEndpointBudget(maxConnections);
        _ = builder.Configure<ConnectionQuotaOptions>(o =>
        {
            o.MaxConnectionsPerIpAddress = perIp;
            o.MaxConnectionsPerWindow = window;
            o.MaxConnectionsPerSubnet = Math.Min(100_000, perIp * 2);
            o.MaxSubnetConnectionsPerWindow = Math.Min(10_000_000, window * 2);
            o.MinConnectionIntervalMs = 0;
        });

        // Per-connection buckets with a soft-only per-IP aggregate. Only these fields: HardLockoutSeconds and MaxSoftViolations also feed every attributed handler's default.
        _ = builder.Configure<TokenBucketOptions>(o =>
        {
            o.CapacityTokens = capacity;
            o.RefillTokensPerSecond = refill;
            o.Partition = RateLimitPartition.Connection;
            o.EndpointAggregateMultiplier = aggregate;
            o.MaxTrackedEndpoints = trackedEndpoints;
        });

        // Every refused request is answered: the default tells a connection once a second, and the client of any other waits for its own timeout.
        _ = builder.Configure<DirectiveGuardOptions>(o => o.DefaultCooldownMs = 0);

        return builder;
    }

    // Budget: 128 opcode keys per connection + 128 per-IP aggregate keys, clamped to 100,000 .. 4,000,000.
    // Past the cap Nalix denies new keys (fail closed), so this must cover live connections x limited opcodes.
    internal static int TrackedEndpointBudget(int maxConnections) => (int)Math.Clamp(maxConnections * 256L, 100_000L, 4_000_000L);
}
