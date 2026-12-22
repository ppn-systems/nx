// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Nx.Domain.Retention;

namespace Nx.Host.Configuration;

/// <summary>
/// Retention purge settings read from <c>NX_RETENTION_*</c> variables. Empty means default; an invalid value fails start-up with the
/// variable name and reason only (never the raw value), because a typo must not silently shorten a retention period.
/// </summary>
internal sealed class RetentionOptions
{
    internal const string EnabledVariable = "NX_RETENTION_PURGE_ENABLED";
    internal const string IntervalVariable = "NX_RETENTION_INTERVAL_MINUTES";
    internal const string BatchSizeVariable = "NX_RETENTION_BATCH_SIZE";
    internal const string GraceVariable = "NX_RETENTION_EXPIRED_MESSAGE_GRACE_MINUTES";
    internal const string SignInDaysVariable = "NX_RETENTION_SIGN_IN_DAYS";
    internal const string AuditDaysVariable = "NX_RETENTION_AUDIT_DAYS";
    internal const string ClearedHistoryVariable = "NX_RETENTION_PURGE_CLEARED_HISTORY";

    public bool Enabled { get; init; } = true;

    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(60);

    public int BatchSize { get; init; } = 500;

    public TimeSpan ExpiredMessageGrace { get; init; } = RetentionPolicy.Defaults.ExpiredMessageGrace;

    public TimeSpan SignInRecordRetention { get; init; } = RetentionPolicy.Defaults.SignInRecordRetention;

    public TimeSpan AuditRetention { get; init; } = RetentionPolicy.Defaults.AuditRetention;

    /// <summary>Irreversible, so off unless an owner opts in.</summary>
    public bool PurgeClearedHistory { get; init; } = RetentionPolicy.Defaults.PurgeClearedHistory;

    /// <summary>Reads the seven variables from the process environment.</summary>
    internal static RetentionOptions FromEnvironment()
        => Parse(
            Environment.GetEnvironmentVariable(EnabledVariable),
            Environment.GetEnvironmentVariable(IntervalVariable),
            Environment.GetEnvironmentVariable(BatchSizeVariable),
            Environment.GetEnvironmentVariable(GraceVariable),
            Environment.GetEnvironmentVariable(SignInDaysVariable),
            Environment.GetEnvironmentVariable(AuditDaysVariable),
            Environment.GetEnvironmentVariable(ClearedHistoryVariable));

    /// <summary>Parses the seven raw values.</summary>
    /// <exception cref="InvalidOperationException">A value is not a bool or is outside its range.</exception>
    internal static RetentionOptions Parse(
        string? enabled,
        string? intervalMinutes,
        string? batchSize,
        string? graceMinutes,
        string? signInDays,
        string? auditDays,
        string? purgeClearedHistory)
        => new()
        {
            Enabled = ParseBool(enabled, EnabledVariable, true),
            Interval = TimeSpan.FromMinutes(ParseInt(intervalMinutes, IntervalVariable, 60, 5, 1440)),
            BatchSize = ParseInt(batchSize, BatchSizeVariable, 500, 50, 5000),
            ExpiredMessageGrace = TimeSpan.FromMinutes(ParseInt(graceMinutes, GraceVariable, (int)RetentionPolicy.Defaults.ExpiredMessageGrace.TotalMinutes, 0, (int)RetentionPolicy.MaximumExpiredMessageGrace.TotalMinutes)),
            SignInRecordRetention = TimeSpan.FromDays(ParseInt(signInDays, SignInDaysVariable, (int)RetentionPolicy.Defaults.SignInRecordRetention.TotalDays, (int)RetentionPolicy.MinimumLogRetention.TotalDays, (int)RetentionPolicy.MaximumLogRetention.TotalDays)),
            AuditRetention = TimeSpan.FromDays(ParseInt(auditDays, AuditDaysVariable, (int)RetentionPolicy.Defaults.AuditRetention.TotalDays, (int)RetentionPolicy.MinimumLogRetention.TotalDays, (int)RetentionPolicy.MaximumLogRetention.TotalDays)),
            PurgeClearedHistory = ParseBool(purgeClearedHistory, ClearedHistoryVariable, RetentionPolicy.Defaults.PurgeClearedHistory),
        };

    /// <summary>The global policy these options describe.</summary>
    internal RetentionPolicy ToPolicy()
        => new(this.ExpiredMessageGrace, this.SignInRecordRetention, this.AuditRetention, this.PurgeClearedHistory);

    private static bool ParseBool(string? raw, string variable, bool fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        return bool.TryParse(raw.Trim(), out bool value)
            ? value
            : throw new InvalidOperationException($"Invalid {variable}: must be true or false.");
    }

    private static int ParseInt(string? raw, string variable, int fallback, int min, int max)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
        {
            throw new InvalidOperationException(
                $"Invalid {variable}: must be an integer from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}.");
        }

        return value;
    }
}
