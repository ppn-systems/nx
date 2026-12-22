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
    public void FirstAttemptDelays_AcrossClients_CoverTheWholeWindow_AndDoNotCluster()
    {
        double window = ReconnectBackoff.FirstWindow.TotalSeconds;
        int bins = (int)(window - ReconnectBackoff.MinDelay.TotalSeconds);
        double[] delays = new double[Clients];
        int[] counts = new int[bins];
        for (int i = 0; i < Clients; i++)
        {
            delays[i] = ReconnectBackoff.DelayFor(0, (i + 0.5) / Clients).TotalSeconds;
            counts[Math.Min(bins - 1, (int)(delays[i] - ReconnectBackoff.MinDelay.TotalSeconds))]++;
        }

        Array.Sort(delays);
        double expectedPerBin = (double)Clients / bins;
        output.WriteLine($"first delays: min={delays[0]:F4}s max={delays[^1]:F4}s bins={string.Join(",", counts)} expected/bin={expectedPerBin:F1}");

        Assert.True(delays[0] >= ReconnectBackoff.MinDelay.TotalSeconds);
        Assert.True(delays[^1] <= window);
        foreach (int c in counts)
        {
            Assert.InRange(c, expectedPerBin * 0.95, expectedPerBin * 1.05);
        }

        double maxGap = 0;
        for (int i = 1; i < delays.Length; i++)
        {
            maxGap = Math.Max(maxGap, delays[i] - delays[i - 1]);
        }

        Assert.True(maxGap <= (window - ReconnectBackoff.MinDelay.TotalSeconds) / Clients * 2d);
    }

    [Fact]
    public void NodeReturnsImmediately_AfterPolicy_PeaksBelowBefore()
    {
        int[] before = Simulate(legacy: true, returnAt: 0);
        int[] after = Simulate(legacy: false, returnAt: 0);
        int beforePeak = before.Max();
        int afterPeak = after.Max();
        int afterFirst5 = after.Take(5).Sum();
        output.WriteLine($"D=0: before peak={beforePeak}/s (first 3 s={before.Take(3).Sum()}), after peak={afterPeak}/s (first 5 s={afterFirst5}, first 7 s={after.Take(7).Sum()})");

        Assert.True(beforePeak >= Clients / MonitorSeconds * 0.9);
        Assert.True(afterPeak <= Clients / MonitorSeconds * 0.9);
        Assert.True(afterPeak <= beforePeak * 0.9);
    }

    [Fact]
    public void WorstCaseOverD_AfterPolicy_IsAtMostAboutHalfOfBefore_AndBelowSixteenHundred()
    {
        int legacyWorst = 0;
        int newWorst = 0;
        int legacyAt = 0;
        int newAt = 0;
        for (int d = 0; d <= 180; d++)
        {
            int l = Simulate(legacy: true, returnAt: d).Max();
            int n = Simulate(legacy: false, returnAt: d).Max();
            if (l > legacyWorst)
            {
                legacyWorst = l;
                legacyAt = d;
            }

            if (n > newWorst)
            {
                newWorst = n;
                newAt = d;
            }
        }

        output.WriteLine($"worst second over D=0..180: before={legacyWorst} (D={legacyAt}s), after={newWorst} (D={newAt}s)");

        Assert.True(legacyWorst >= 2000);
        Assert.True(newWorst <= 1600);
        Assert.True(newWorst <= legacyWorst * 0.6);
    }

    [Fact]
    public void SustainedLoad_InLongOutage_IsNotHigherThanBefore()
    {
        double legacyMean = 0;
        double newMean = 0;
        for (int i = 0; i < Clients; i++)
        {
            double j = (i + 0.5) / Clients;
            legacyMean += LegacyDelayFor(5, j);
            newMean += ReconnectBackoff.DelayFor(5, j).TotalSeconds;
        }

        legacyMean /= Clients;
        newMean /= Clients;
        output.WriteLine($"mean delay at the cap: before={legacyMean:F2}s ({Clients / legacyMean:F0}/s), after={newMean:F2}s ({Clients / newMean:F0}/s)");

        Assert.True(newMean >= legacyMean);
    }

    private static double LegacyDelayFor(int attempt, double j)
    {
        int a = Math.Clamp(attempt, 0, 5);
        double seconds = Math.Min(30d, Math.Pow(2d, a));
        return seconds * (0.8 + (0.4 * Math.Clamp(j, 0d, 1d)));
    }

    /// <summary>Per-second counts of each client's first attempt at or after the instant the node accepts connections.</summary>
    private static int[] Simulate(bool legacy, double returnAt)
    {
        Random rng = new(Seed);
        int[] bins = new int[400];
        for (int i = 0; i < Clients; i++)
        {
            double t = MonitorSeconds * (i + 0.5) / Clients;
            int attempt = 0;
            if (!legacy)
            {
                t += ReconnectBackoff.DelayFor(attempt++, rng.NextDouble()).TotalSeconds;
            }

            while (t < returnAt)
            {
                double j = rng.NextDouble();
                t += legacy ? LegacyDelayFor(attempt++, j) : ReconnectBackoff.DelayFor(attempt++, j).TotalSeconds;
            }

            bins[Math.Min(bins.Length - 1, (int)(t - returnAt))]++;
        }

        return bins;
    }
}
