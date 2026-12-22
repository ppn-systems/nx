// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Sessions;

/// <summary>Reconnect delay schedule: a floor plus an exponentially growing full-jitter window.</summary>
public static class ReconnectBackoff
{
    /// <summary>How often a connected session checks that its connection is alive.</summary>
    public static readonly TimeSpan MonitorInterval = TimeSpan.FromSeconds(3);

    /// <summary>The shortest wait before any reconnect attempt that follows a drop or a failure.</summary>
    public static readonly TimeSpan MinDelay = TimeSpan.FromSeconds(1);

    /// <summary>The ceiling of the wait before the first attempt after a drop; later ceilings double from it.</summary>
    public static readonly TimeSpan FirstWindow = TimeSpan.FromSeconds(4);

    /// <summary>The largest ceiling any wait can reach.</summary>
    public static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(60);

    /// <summary>How long a resumed connection must stay up before the attempt counter starts over.</summary>
    public static readonly TimeSpan StableUptime = TimeSpan.FromSeconds(30);

    /// <summary>
    /// <c>min(MaxDelay, FirstWindow × 2^attempt)</c>; attempt clamped to 0..6.
    /// </summary>
    /// <param name="attempt">Zero-based number of consecutive failed or flapping attempts.</param>
    /// <returns>The upper bound of the wait for that attempt.</returns>
    public static TimeSpan CeilingFor(int attempt)
    {
        int a = Math.Clamp(attempt, 0, 6);
        double seconds = Math.Min(MaxDelay.TotalSeconds, FirstWindow.TotalSeconds * Math.Pow(2d, a));
        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>
    /// <c>MinDelay + (CeilingFor(attempt) − MinDelay) × jitter</c>: uniform over [MinDelay, ceiling] for a uniform sample.
    /// </summary>
    /// <param name="attempt">Zero-based number of consecutive failed or flapping attempts.</param>
    /// <param name="jitterSample">A sample in [0, 1]; out-of-range values are clamped and NaN is treated as 0.5.</param>
    /// <returns>The wait before the next attempt.</returns>
    public static TimeSpan DelayFor(int attempt, double jitterSample)
    {
        double j = double.IsNaN(jitterSample) ? 0.5 : Math.Clamp(jitterSample, 0d, 1d);
        double floor = MinDelay.TotalSeconds;
        double span = CeilingFor(attempt).TotalSeconds - floor;
        return TimeSpan.FromSeconds(floor + (span * j));
    }
}
