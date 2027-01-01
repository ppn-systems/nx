// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace Nx.Application.Identity.Sessions;

/// <summary>
/// Tracks failed authentication attempts per connection key and signals disconnect past <see cref="MaxFailedAttemptsPerConnection"/>.
/// </summary>
public sealed class ConnectionAuthThrottle
{
    /// <summary>Maximum number of failed sign-in attempts before disconnecting.</summary>
    public const int MaxFailedAttemptsPerConnection = 5;

    /// <summary>Maximum failed sign-ins for one (organization, email) pair before it is locked out.</summary>
    public const int MaxFailedAttemptsPerAccount = 5;

    /// <summary>Upper bound on tracked account keys, so unauthenticated traffic cannot grow memory without limit.</summary>
    public const int MaxTrackedAccounts = 20_000;

    /// <summary>Idle time after which an account's failure count restarts.</summary>
    public static readonly TimeSpan AccountFailureWindow = TimeSpan.FromMinutes(30);

    /// <summary>Lockout applied at the fifth failure; doubles with each further failure.</summary>
    public static readonly TimeSpan BaseLockout = TimeSpan.FromSeconds(30);

    /// <summary>Longest lockout ever applied.</summary>
    public static readonly TimeSpan MaxLockout = TimeSpan.FromMinutes(15);

    private const int FailureSaturation = 30;

    private readonly ConcurrentDictionary<ulong, int> _failedAttempts = new();
    private readonly ConcurrentDictionary<string, AccountEntry> _accounts = new(StringComparer.Ordinal);
    private int _purging;

    private readonly record struct AccountEntry(int Failures, DateTimeOffset LastFailureAt, DateTimeOffset LockedUntil);

    /// <summary>Number of account keys currently tracked.</summary>
    public int TrackedAccountCount => _accounts.Count;

    /// <summary>Builds the lockout key from an already normalized organization slug and email.</summary>
    public static string BuildAccountKey(string normalizedOrganizationSlug, string normalizedEmail)
        => $"{normalizedOrganizationSlug}\n{normalizedEmail}";

    /// <summary>Returns <see langword="true"/> while the account key is locked out.</summary>
    public bool IsAccountLocked(string accountKey, DateTimeOffset nowUtc)
        => _accounts.TryGetValue(accountKey, out AccountEntry entry) && nowUtc < entry.LockedUntil;

    /// <summary>
    /// Records a failed sign-in for an account key, whether or not the account exists, and returns the lockout
    /// this failure applied (<see cref="TimeSpan.Zero"/> when it did not lock).
    /// </summary>
    public TimeSpan RecordAccountFailure(string accountKey, DateTimeOffset nowUtc)
    {
        if (!_accounts.ContainsKey(accountKey) && _accounts.Count >= MaxTrackedAccounts)
        {
            this.MakeRoom(nowUtc);
            if (_accounts.Count >= MaxTrackedAccounts)
            {
                // Everything tracked is currently locked: refuse to grow rather than evict an active lockout.
                return TimeSpan.Zero;
            }
        }

        AccountEntry applied = _accounts.AddOrUpdate(
            accountKey,
            static (_, now) => Next(default, now),
            static (_, previous, now) => Next(previous, now),
            nowUtc);

        return applied.LockedUntil > nowUtc ? applied.LockedUntil - nowUtc : TimeSpan.Zero;
    }

    /// <summary>Forgets failures for an account key after a successful sign-in.</summary>
    public void ClearAccount(string accountKey)
        => _ = _accounts.TryRemove(accountKey, out _);

    private static AccountEntry Next(AccountEntry previous, DateTimeOffset now)
    {
        int failures = previous.Failures > 0 && now - previous.LastFailureAt <= AccountFailureWindow
            ? Math.Min(previous.Failures + 1, FailureSaturation)
            : 1;

        DateTimeOffset lockedUntil = default;
        if (failures >= MaxFailedAttemptsPerAccount)
        {
            double seconds = BaseLockout.TotalSeconds * Math.Pow(2, failures - MaxFailedAttemptsPerAccount);
            TimeSpan lockout = TimeSpan.FromSeconds(Math.Min(MaxLockout.TotalSeconds, seconds));
            lockedUntil = now + lockout;
        }

        return new AccountEntry(failures, now, lockedUntil);
    }

    /// <summary>
    /// Frees space when the table is full: first drops expired, unlocked entries, then the oldest 10 percent of
    /// unlocked entries. Locked entries are never evicted, which keeps the cap an upper bound on memory.
    /// </summary>
    private void MakeRoom(DateTimeOffset nowUtc)
    {
        if (Interlocked.CompareExchange(ref _purging, 1, 0) != 0)
        {
            return;
        }

        try
        {
            foreach (KeyValuePair<string, AccountEntry> pair in _accounts)
            {
                if (nowUtc >= pair.Value.LockedUntil && nowUtc - pair.Value.LastFailureAt > AccountFailureWindow)
                {
                    _ = _accounts.TryRemove(pair);
                }
            }

            if (_accounts.Count < MaxTrackedAccounts)
            {
                return;
            }

            List<KeyValuePair<string, AccountEntry>> unlocked = new();
            foreach (KeyValuePair<string, AccountEntry> pair in _accounts)
            {
                if (nowUtc >= pair.Value.LockedUntil)
                {
                    unlocked.Add(pair);
                }
            }

            unlocked.Sort(static (a, b) => a.Value.LastFailureAt.CompareTo(b.Value.LastFailureAt));
            int remove = Math.Min(unlocked.Count, Math.Max(1, MaxTrackedAccounts / 10));
            for (int i = 0; i < remove; i++)
            {
                _ = _accounts.TryRemove(unlocked[i]);
            }
        }
        finally
        {
            _ = Interlocked.Exchange(ref _purging, 0);
        }
    }

    /// <summary>
    /// Increments the failed sign-in counter for <paramref name="connectionKey"/> and returns
    /// <see langword="true"/> once <see cref="MaxFailedAttemptsPerConnection"/> is reached.
    /// </summary>
    public bool RecordFailedAttempt(ulong connectionKey)
    {
        int next = _failedAttempts.AddOrUpdate(connectionKey, 1, static (_, count) => count + 1);
        return next >= MaxFailedAttemptsPerConnection;
    }

    /// <summary>Clears any tracking state associated with <paramref name="connectionKey"/>.</summary>
    public void ClearConnection(ulong connectionKey)
        => _ = _failedAttempts.TryRemove(connectionKey, out _);
}
