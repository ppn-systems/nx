// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Socket.Sessions.Tests;

/// <summary>
/// Deterministic model of a fleet reconnecting after a node restart. The numbers are computed from a seeded
/// simulation, not measured in production.
/// </summary>
public sealed class ReconnectStormModelTests(ITestOutputHelper output)
{
    private const int Clients = 4096;
    private const int Seed = 20261219;
    private const double MonitorSeconds = 3d;

    [Fact]
    public void NodeReturnsImmediately_PeakStaysBelowTheMonitorRate()
    {
        int[] attempts = Simulate(returnAt: 0);
        output.WriteLine($"D=0: peak={attempts.Max()}/s (first 5 s={attempts.Take(5).Sum()}, first 7 s={attempts.Take(7).Sum()})");

        Assert.True(attempts.Max() <= Clients / MonitorSeconds * 0.9);
    }

    [Fact]
    public void WorstCaseOverD_IsBelowSixteenHundred()
    {
        int worst = 0;
        int worstAt = 0;
        for (int d = 0; d <= 180; d++)
        {
            int peak = Simulate(returnAt: d).Max();
            if (peak > worst)
            {
                worst = peak;
                worstAt = d;
            }
        }

        output.WriteLine($"worst second over D=0..180: {worst} (D={worstAt}s)");

        Assert.True(worst <= 1600);
    }

    /// <summary>Per-second counts of each client's first attempt at or after the instant the node accepts connections.</summary>
    private static int[] Simulate(double returnAt)
    {
        Random rng = new(Seed);
        int[] bins = new int[400];
        for (int i = 0; i < Clients; i++)
        {
            double t = MonitorSeconds * (i + 0.5) / Clients;
            int attempt = 0;
            t += ReconnectBackoff.DelayFor(attempt++, rng.NextDouble()).TotalSeconds;
            while (t < returnAt)
            {
                t += ReconnectBackoff.DelayFor(attempt++, rng.NextDouble()).TotalSeconds;
            }

            bins[Math.Min(bins.Length - 1, (int)(t - returnAt))]++;
        }

        return bins;
    }
}
