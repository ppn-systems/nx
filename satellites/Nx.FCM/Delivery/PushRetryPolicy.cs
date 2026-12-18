// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.FCM.Delivery;

/// <summary>Per-job retry schedule: 10 s, 1 min, 5 min, 30 min; the fifth failed attempt is final.</summary>
internal static class PushRetryPolicy
{
    /// <summary>Maximum delivery attempts per job.</summary>
    public const int MaxAttempts = 5;

    private static readonly TimeSpan[] s_delays =
    [
        TimeSpan.FromSeconds(10),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
    ];

    /// <summary>
    /// Returns the delay before the next attempt after <paramref name="attempts"/> attempts (including the one that just
    /// failed), or <see langword="null"/> when the budget is exhausted. A provider <paramref name="retryAfter"/> may only lengthen it.
    /// </summary>
    public static TimeSpan? NextDelay(int attempts, TimeSpan? retryAfter)
    {
        if (attempts >= MaxAttempts)
        {
            return null;
        }

        TimeSpan delay = s_delays[Math.Clamp(attempts - 1, 0, s_delays.Length - 1)];
        return retryAfter is { } hinted && hinted > delay ? hinted : delay;
    }
}
