// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Retention;

/// <summary>
/// Retention periods applied to one organization by the purge job. The numbers are engineering defaults taken from the
/// Vietnam PDP compliance reference and need legal sign-off before production use.
/// </summary>
/// <param name="ExpiredMessageGrace">How long after <c>expires_at</c> a disappearing message is tombstoned (it is hidden on read from <c>expires_at</c>).</param>
/// <param name="SignInRecordRetention">How long sign-in audit rows and revoked or expired device sessions are kept.</param>
/// <param name="AuditRetention">How long every other audit row is kept.</param>
/// <param name="PurgeClearedHistory">Whether messages nobody can read any more (cleared by every member) are tombstoned.</param>
public sealed record RetentionPolicy(
    TimeSpan ExpiredMessageGrace,
    TimeSpan SignInRecordRetention,
    TimeSpan AuditRetention,
    bool PurgeClearedHistory)
{
    /// <summary>Shortest accepted audit or sign-in retention.</summary>
    public static readonly TimeSpan MinimumLogRetention = TimeSpan.FromDays(90);

    /// <summary>Longest accepted audit or sign-in retention.</summary>
    public static readonly TimeSpan MaximumLogRetention = TimeSpan.FromDays(3650);

    /// <summary>Longest accepted grace for expired messages.</summary>
    public static readonly TimeSpan MaximumExpiredMessageGrace = TimeSpan.FromDays(7);

    /// <summary>Global defaults: 1 h grace, 365 d sign-in records, 730 d audit rows, cleared-history purge off (irreversible, needs an owner opt-in).</summary>
    public static RetentionPolicy Defaults { get; } = new(TimeSpan.FromHours(1), TimeSpan.FromDays(365), TimeSpan.FromDays(730), false);

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> (parameter name only) when a period is outside its accepted range.</summary>
    public void Validate()
    {
        if (this.ExpiredMessageGrace < TimeSpan.Zero || this.ExpiredMessageGrace > MaximumExpiredMessageGrace)
        {
            throw new ArgumentOutOfRangeException(nameof(this.ExpiredMessageGrace));
        }

        if (this.SignInRecordRetention < MinimumLogRetention || this.SignInRecordRetention > MaximumLogRetention)
        {
            throw new ArgumentOutOfRangeException(nameof(this.SignInRecordRetention));
        }

        if (this.AuditRetention < MinimumLogRetention || this.AuditRetention > MaximumLogRetention)
        {
            throw new ArgumentOutOfRangeException(nameof(this.AuditRetention));
        }
    }
}
