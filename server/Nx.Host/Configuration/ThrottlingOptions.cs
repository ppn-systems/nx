// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using Nalix.Hosting;
using Nalix.Network.Options;
using Nx.Handlers.Throttling;

namespace Nx.Host.Configuration;

/// <summary>
/// Per-client-address throttling: connection quotas and the per-address packet-limit multiple. Defaults are sized for an office behind one NAT address.
/// </summary>
internal sealed class ThrottlingOptions
{
    internal const string MaxConnectionsPerIpVariable = "NX_MAX_CONNECTIONS_PER_IP";
    internal const string ConnectAttemptsVariable = "NX_CONNECT_ATTEMPTS_PER_IP_WINDOW";
    internal const string AddressFactorVariable = "NX_RATE_LIMIT_IP_FACTOR";

    public int MaxConnectionsPerIp { get; init; } = 600;

    public int ConnectAttemptsPerWindow { get; init; } = 1500;

    public int AddressFactor { get; init; } = 50;

    public RateLimitSettings RateLimit => RateLimitSettings.Default with { AddressFactor = this.AddressFactor };

    /// <summary>Parses the three environment values; empty means default, and errors name the variable only, never the value.</summary>
    internal static ThrottlingOptions Parse(string? perIp, string? window, string? factor)
        => new()
        {
            MaxConnectionsPerIp = ParseInt(perIp, MaxConnectionsPerIpVariable, 600, 1, 10_000),
            ConnectAttemptsPerWindow = ParseInt(window, ConnectAttemptsVariable, 1500, 1, 1_000_000),
            AddressFactor = ParseInt(factor, AddressFactorVariable, 50, 1, 1000),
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
    internal INetworkApplicationBuilder Apply(INetworkApplicationBuilder builder)
    {
        int perIp = this.MaxConnectionsPerIp;
        int window = this.ConnectAttemptsPerWindow;
        _ = builder.Configure<ConnectionQuotaOptions>(o =>
        {
            o.MaxConnectionsPerIpAddress = perIp;
            o.MaxConnectionsPerWindow = window;
            o.MaxConnectionsPerSubnet = Math.Min(100_000, perIp * 2);
            o.MaxSubnetConnectionsPerWindow = Math.Min(10_000_000, window * 2);
            o.MinConnectionIntervalMs = 0;
        });

        return builder;
    }
}
