// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Npgsql;

namespace Nx.Host.Configuration;

/// <summary>
/// Derives the session-resume admission slot count from the node (connections, Npgsql pool, CPUs) with one optional override.
/// </summary>
internal static class ResumeAdmissionSizing
{
    internal const string OverrideVariable = "NX_RESUME_MAX_CONCURRENT";

    private const int DefaultPoolMax = 100;
    private const int PostgresReserve = 3;
    private const int CheckoutsPerResume = 6;
    private const int SlotsPerCpu = 8;
    private const int MinSlots = 2;
    private const int MaxSlots = 64;

    /// <summary>Empty means derived; otherwise an integer 1..256. Errors name the variable only, never the value.</summary>
    internal static int? ParseOverride(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < 1 || value > 256)
        {
            throw new InvalidOperationException($"{OverrideVariable} must be an integer from 1 to 256.");
        }

        return value;
    }

    /// <summary>Reads <c>Maximum Pool Size</c> from the connection string (Npgsql default 100); never echoes the string.</summary>
    internal static int ResolvePoolMax(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return DefaultPoolMax;
        }

        try
        {
            return new NpgsqlConnectionStringBuilder(connectionString).MaxPoolSize;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return DefaultPoolMax;
        }
    }

    /// <summary>clamp(min((pool-3)/6, cpus*8, maxConnections), 2, 64), or the override when given.</summary>
    internal static int Compute(int maxConnections, int poolMax, int cpuCount, int? overrideSlots)
    {
        if (overrideSlots.HasValue)
        {
            return overrideSlots.Value;
        }

        int byPool = Math.Max(poolMax - PostgresReserve, 1) / CheckoutsPerResume;
        int byCpu = Math.Max(cpuCount, 1) * SlotsPerCpu;
        int byConnections = Math.Max(maxConnections, 1);
        return Math.Clamp(Math.Min(byPool, Math.Min(byCpu, byConnections)), MinSlots, MaxSlots);
    }
}
