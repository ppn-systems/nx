// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Pure retry schedule for inbound provider events: exponential backoff from <see cref="BaseDelay"/> capped at
/// <see cref="MaxDelay"/>, and an attempt ceiling after which a transient failure is dead-lettered. The attempt count
/// (not a wall-clock deadline) is used because the claim increments it on every claim, including stale-lease reclaims
/// after a crash, so a payload that kills the process can never loop forever.
/// </summary>
internal sealed class InboundRetryPolicy
{
    private const int MaxExponent = 10;

    /// <summary>Initializes a new <see cref="InboundRetryPolicy"/>.</summary>
    public InboundRetryPolicy(TimeSpan baseDelay, TimeSpan maxDelay, int maxAttempts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(baseDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDelay, baseDelay);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);

        this.BaseDelay = baseDelay;
        this.MaxDelay = maxDelay;
        this.MaxAttempts = maxAttempts;
    }

    /// <summary>Gets the default policy: 30 s doubling to 30 min, 50 attempts (about 22.5 hours).</summary>
    public static InboundRetryPolicy Default { get; } = new(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(30), 50);

    /// <summary>Gets the delay after the first failed attempt.</summary>
    public TimeSpan BaseDelay { get; }

    /// <summary>Gets the largest delay between attempts.</summary>
    public TimeSpan MaxDelay { get; }

    /// <summary>Gets the attempt number whose failure is dead-lettered.</summary>
    public int MaxAttempts { get; }

    /// <summary>Gets the delay before the next attempt after attempt number <paramref name="attempt"/> failed.</summary>
    public TimeSpan DelayAfterAttempt(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        int exponent = Math.Min(attempt - 1, MaxExponent);
        double seconds = this.BaseDelay.TotalSeconds * (1 << exponent);
        return TimeSpan.FromSeconds(Math.Min(seconds, this.MaxDelay.TotalSeconds));
    }

    /// <summary>Gets whether a failure of attempt number <paramref name="attempt"/> must be dead-lettered.</summary>
    public bool IsExhaustedAfterFailure(int attempt) => attempt >= this.MaxAttempts;

    /// <summary>Gets whether an event claimed as attempt number <paramref name="attempt"/> is already past the ceiling.</summary>
    public bool IsAlreadyExhausted(int attempt) => attempt > this.MaxAttempts;
}
