// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.UI.ViewModels.Performance;
using Xunit;

namespace Nx.UI.Tests.Performance;

public sealed class PerformanceRecorderTests
{
    [Theory]
    [InlineData(1, 40)]
    [InlineData(10, 199)]
    [InlineData(200, 2_000)]
    [InlineData(1_000, 240_000)]
    public void PercentilesAreWithinTheirLimit_AndTheWorstAndTheCountsExact(int low, int high)
    {
        Random random = new(7);
        double[] gaps = [.. Enumerable.Range(0, 1_001).Select(_ => low + (random.NextDouble() * (high - low)))];
        DurationStatistics statistics = new();
        foreach (double gap in gaps)
        {
            statistics.Add(TimeSpan.FromMilliseconds(gap));
        }

        double[] sorted = [.. gaps.Select(g => TimeSpan.FromMilliseconds(g).TotalMilliseconds).Order()];
        foreach (int percent in (int[])[50, 95, 99])
        {
            AssertWithin(sorted[(int)Math.Ceiling(sorted.Length * percent / 100.0) - 1], statistics.Percentile(percent));
        }

        Assert.Equal(sorted.Length, statistics.Count);
        Assert.Equal(sorted[^1], statistics.Worst.TotalMilliseconds);
        Assert.Equal(sorted.Count(g => g > 25), statistics.Over25);
        Assert.Equal(sorted.Count(g => g > 50), statistics.Over50);
        Assert.Equal(sorted.Count(g => g > 100), statistics.Over100);
        Assert.Equal(sorted.Count(g => g > 700), statistics.Over700);
    }

    [Theory]
    [InlineData(25, 0, 0, 0, 0)]
    [InlineData(50, 1, 0, 0, 0)]
    [InlineData(100, 1, 1, 0, 0)]
    [InlineData(200, 1, 1, 1, 0)]
    [InlineData(201, 1, 1, 1, 0)]
    [InlineData(700, 1, 1, 1, 0)]
    [InlineData(701, 1, 1, 1, 1)]
    public void AGapOnALimit_IsNotOverIt(int milliseconds, int over25, int over50, int over100, int over700)
    {
        DurationStatistics statistics = new();
        statistics.Add(TimeSpan.FromMilliseconds(milliseconds));

        Assert.Equal(
            (over25, over50, over100, over700),
            (statistics.Over25, statistics.Over50, statistics.Over100, statistics.Over700));
        AssertWithin(milliseconds, statistics.Percentile(50));
    }

    [Fact]
    public void GapsPastTheEndOfTheHistogram_AreCounted_AndAnsweredWithTheWorst()
    {
        DurationStatistics statistics = new();
        statistics.Add(TimeSpan.FromMinutes(12));
        statistics.Add(TimeSpan.FromMinutes(20));

        Assert.Equal(2, statistics.Count);
        Assert.Equal(2, statistics.Over700);
        Assert.Equal(TimeSpan.FromMinutes(20), statistics.Worst);
        Assert.Equal(TimeSpan.FromMinutes(20).TotalMilliseconds, statistics.Percentile(99));
    }

    [Fact]
    public void AStillList_AddsNothingToItsOwnNumbers()
    {
        PerformanceRecorder recorder = new();

        recorder.Frame(TimeSpan.FromMilliseconds(800), moved: 0);
        recorder.Frame(TimeSpan.FromMilliseconds(30), moved: 1 << (int)PerformanceList.Messages);

        Assert.Equal(1, recorder.List(PerformanceList.Messages).Count);
        Assert.Equal(TimeSpan.FromMilliseconds(30), recorder.List(PerformanceList.Messages).Worst);
        Assert.Equal(0, recorder.List(PerformanceList.Chats).Count);
        Assert.Equal(1, recorder.Other.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(800), recorder.Other.Worst);
    }

    [Fact]
    public void FortyThousandFrames_AllocateNothing()
    {
        PerformanceRecorder recorder = new();
        Count(recorder, 1_000);
        long before = GC.GetAllocatedBytesForCurrentThread();

        Count(recorder, 40_000);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void TheReport_HasEveryKeyOfTheFixedList_AndLeavesTheDeviceOutOnAComputer()
    {
        PerformanceRecorder recorder = new();
        recorder.Frame(TimeSpan.FromMilliseconds(16), moved: 0b1111);
        recorder.Opened(TimeSpan.FromMilliseconds(120), waited: false);
        recorder.Opened(TimeSpan.FromMilliseconds(900), waited: true);

        Dictionary<string, string> phone = Parse(PerformanceReport.Write(recorder, TimeSpan.FromSeconds(61.9), new PerformanceDevice("9.9.9", "Maker Model", "Some OS\n1", 8)));
        Dictionary<string, string> computer = Parse(PerformanceReport.Write(recorder, TimeSpan.Zero, new PerformanceDevice("9.9.9", Device: null, "Some OS", 8)));

        Assert.Equal(PerformanceReport.Keys, phone.Keys);
        Assert.Equal(PerformanceReport.Keys.Where(static k => k != "device"), computer.Keys);
        Assert.Equal(
            ("Maker Model", "Some OS 1", "8", "61", "1", "120", "1", "900"),
            (phone["device"], phone["os"], phone["cores"], phone["seconds"], phone["room.count"], phone["room.worst_ms"], phone["room_waited.count"], phone["room_waited.worst_ms"]));
    }

    [Fact]
    public void AListOrRoomThatCountedNothing_HasItsCountAndNoTimes()
    {
        Dictionary<string, string> numbers = Parse(PerformanceReport.Write(new PerformanceRecorder(), TimeSpan.Zero, new PerformanceDevice("9.9.9", Device: null, "Some OS", 8)));

        Assert.Equal(
            PerformanceReport.Keys.Where(static k => k != "device" && (k.StartsWith("other.", StringComparison.Ordinal) || !k.EndsWith("_ms", StringComparison.Ordinal) || k.Contains(".over_", StringComparison.Ordinal))),
            numbers.Keys);
        Assert.Equal(("0", "0"), (numbers["chats.frames"], numbers["room.count"]));
    }

    internal static Dictionary<string, string> Parse(string report)
        => report.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => line.Split('=', 2))
            .ToDictionary(static part => part[0], static part => part[1]);

    private static void Count(PerformanceRecorder recorder, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            recorder.Frame(TimeSpan.FromTicks(i * 977L), i % 16);
            recorder.Opened(TimeSpan.FromTicks(i * 131L), (i & 1) == 0);
        }
    }

    private static void AssertWithin(double exact, double given)
        => Assert.InRange(given, exact - Math.Max(1, exact <= 200 ? 1 : exact * 0.05), exact + Math.Max(1, exact <= 200 ? 1 : exact * 0.05));
}
