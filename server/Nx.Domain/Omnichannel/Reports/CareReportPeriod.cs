// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Reports;

/// <summary>
/// A report period: whole local days at a fixed offset from UTC. The offset is a whole number of quarter hours, so that a day border is
/// also a border of the quarter-hour counters.
/// </summary>
/// <param name="FromUtc">Start (inclusive).</param>
/// <param name="ToUtc">End (exclusive).</param>
/// <param name="UtcOffset">Offset the days are cut at.</param>
public readonly record struct CareReportPeriod(DateTimeOffset FromUtc, DateTimeOffset ToUtc, TimeSpan UtcOffset)
{
    /// <summary>Longest period one report covers, in days.</summary>
    public const int MaxDays = 92;

    private const int MaxOffsetMinutes = 14 * 60;
    private const int OffsetStepMinutes = 15;

    // Keeps the arithmetic on days inside what DateTimeOffset can hold.
    private const long MaxUnixMs = 100_000_000_000_000;

    /// <summary>Number of days of the period.</summary>
    public int Days => (int)((this.ToUtc - this.FromUtc).Ticks / TimeSpan.TicksPerDay);

    /// <summary>Accepts one to <see cref="MaxDays"/> whole local days.</summary>
    public static bool TryCreate(long fromUnixMs, long toUnixMs, int utcOffsetMinutes, out CareReportPeriod period)
    {
        period = default;
        if (utcOffsetMinutes is < -MaxOffsetMinutes or > MaxOffsetMinutes
            || utcOffsetMinutes % OffsetStepMinutes != 0
            || fromUnixMs < 0
            || toUnixMs > MaxUnixMs
            || toUnixMs <= fromUnixMs)
        {
            return false;
        }

        const long dayMs = TimeSpan.TicksPerDay / TimeSpan.TicksPerMillisecond;
        long offsetMs = utcOffsetMinutes * 60_000L;
        long length = toUnixMs - fromUnixMs;
        if ((fromUnixMs + offsetMs) % dayMs != 0 || length % dayMs != 0 || length / dayMs > MaxDays)
        {
            return false;
        }

        period = new CareReportPeriod(
            DateTimeOffset.FromUnixTimeMilliseconds(fromUnixMs),
            DateTimeOffset.FromUnixTimeMilliseconds(toUnixMs),
            TimeSpan.FromMinutes(utcOffsetMinutes));
        return true;
    }
}
