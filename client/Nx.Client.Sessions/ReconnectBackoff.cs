// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Client.Sessions;

/// <summary>Reconnect delay schedule.</summary>
public static class ReconnectBackoff
{
    /// <summary>How often a connected session checks that its connection is alive.</summary>
    public static readonly TimeSpan MonitorInterval = TimeSpan.FromSeconds(3);

    /// <summary>
    /// <c>min(30 s, 1 s × 2^attempt) × (0.8 + 0.4 × jitter)</c>; attempt clamped to 0..5, jitter to [0, 1].
    /// </summary>
    public static TimeSpan DelayFor(int attempt, double jitterSample)
    {
        int a = Math.Clamp(attempt, 0, 5);
        double j = double.IsNaN(jitterSample) ? 0.5 : Math.Clamp(jitterSample, 0d, 1d);
        double seconds = Math.Min(30d, Math.Pow(2d, a));
        return TimeSpan.FromSeconds(seconds * (0.8 + (0.4 * j)));
    }
}
