// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Host.Configuration;

/// <summary>
/// PDP data-subject request settings read from <c>NX_DSR_*</c> variables. Empty means default; an invalid value fails start-up
/// with the variable name and range only (never the raw value).
/// </summary>
internal sealed class DataSubjectOptions
{
    internal const string DueDaysVariable = "NX_DSR_DUE_DAYS";
    internal const string ExportTtlDaysVariable = "NX_DSR_EXPORT_TTL_DAYS";
    internal const string ExportMaxBytesVariable = "NX_DSR_EXPORT_MAX_BYTES";
    internal const string PollSecondsVariable = "NX_DSR_POLL_SECONDS";

    private const long OneMiB = 1024L * 1024;

    /// <summary>Response deadline in days (default 15, 1 to 90).</summary>
    public int DueDays { get; init; } = DataSubjectPolicy.DefaultDueDays;

    /// <summary>Export retention in days (default 7, 1 to 30).</summary>
    public int ExportTtlDays { get; init; } = DataSubjectPolicy.DefaultExportTtlDays;

    /// <summary>Maximum export size in bytes (default 512 MiB, 1 MiB to 4 GiB).</summary>
    public long ExportMaxBytes { get; init; } = DataSubjectPolicy.DefaultExportMaxBytes;

    /// <summary>Worker poll interval (default 10 s, 2 to 300 s).</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Reads the four variables from the process environment.</summary>
    internal static DataSubjectOptions FromEnvironment()
        => Parse(
            Environment.GetEnvironmentVariable(DueDaysVariable),
            Environment.GetEnvironmentVariable(ExportTtlDaysVariable),
            Environment.GetEnvironmentVariable(ExportMaxBytesVariable),
            Environment.GetEnvironmentVariable(PollSecondsVariable));

    /// <summary>Parses the four raw values.</summary>
    /// <exception cref="InvalidOperationException">A value is not an integer or is outside its range.</exception>
    internal static DataSubjectOptions Parse(string? dueDays, string? exportTtlDays, string? exportMaxBytes, string? pollSeconds)
        => new()
        {
            DueDays = (int)ParseLong(dueDays, DueDaysVariable, DataSubjectPolicy.DefaultDueDays, 1, 90),
            ExportTtlDays = (int)ParseLong(exportTtlDays, ExportTtlDaysVariable, DataSubjectPolicy.DefaultExportTtlDays, 1, 30),
            ExportMaxBytes = ParseLong(exportMaxBytes, ExportMaxBytesVariable, DataSubjectPolicy.DefaultExportMaxBytes, OneMiB, 4096 * OneMiB),
            PollInterval = TimeSpan.FromSeconds(ParseLong(pollSeconds, PollSecondsVariable, 10, 2, 300)),
        };

    /// <summary>The settings the service and job runner take.</summary>
    internal DataSubjectSettings ToSettings() => new(this.DueDays, this.ExportTtlDays, this.ExportMaxBytes);

    private static long ParseLong(string? raw, string variable, long fallback, long min, long max)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        if (!long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) || value < min || value > max)
        {
            throw new InvalidOperationException(
                $"Invalid {variable}: must be an integer from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}.");
        }

        return value;
    }
}
