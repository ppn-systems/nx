// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Performance;

/// <summary>
/// Durations counted in a fixed histogram, so that a long measurement holds no more than a short one. Up to 200 ms a
/// bucket is 1 ms wide, above it 5 % of its lower edge; the worst and the counts over the limits are exact.
/// </summary>
public sealed class DurationStatistics
{
    // The first bucket of 5 % steps starts just above 200 ms, so that 200 ms itself is still counted to the millisecond.
    private const int LinearBuckets = 201;
    private const double Growth = 1.05;

    // Ten minutes, twice as long as a measurement runs.
    private const double EndMilliseconds = 600_000;

    private static readonly int s_geometricBuckets = (int)Math.Ceiling(Math.Log(EndMilliseconds / LinearBuckets) / Math.Log(Growth));
    private static readonly double s_logGrowth = Math.Log(Growth);

    private static readonly TimeSpan s_over25 = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan s_over50 = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan s_over100 = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan s_over700 = TimeSpan.FromMilliseconds(700);

    // The last one holds what is past the end.
    private readonly int[] _buckets = new int[LinearBuckets + s_geometricBuckets + 1];

    /// <summary>How many durations were counted.</summary>
    public int Count { get; private set; }

    /// <summary>The longest of them.</summary>
    public TimeSpan Worst { get; private set; }

    /// <summary>How many took longer than 25 ms.</summary>
    public int Over25 { get; private set; }

    /// <summary>How many took longer than 50 ms.</summary>
    public int Over50 { get; private set; }

    /// <summary>How many took longer than 100 ms.</summary>
    public int Over100 { get; private set; }

    /// <summary>How many took longer than 700 ms.</summary>
    public int Over700 { get; private set; }

    /// <summary>Counts one duration. Allocates nothing.</summary>
    public void Add(TimeSpan duration)
    {
        this.Count++;
        if (duration > this.Worst)
        {
            this.Worst = duration;
        }

        this.Over25 += duration > s_over25 ? 1 : 0;
        this.Over50 += duration > s_over50 ? 1 : 0;
        this.Over100 += duration > s_over100 ? 1 : 0;
        this.Over700 += duration > s_over700 ? 1 : 0;
        _buckets[BucketOf(duration.TotalMilliseconds)]++;
    }

    /// <summary>
    /// The duration that <paramref name="percent"/> of a hundred do not exceed (nearest rank), in milliseconds; 0 when
    /// nothing was counted.
    /// </summary>
    public double Percentile(int percent)
    {
        if (this.Count == 0)
        {
            return 0;
        }

        long rank = Math.Max(1, (((long)this.Count * percent) + 99) / 100);
        long seen = 0;
        for (int i = 0; i < _buckets.Length - 1; i++)
        {
            seen += _buckets[i];
            if (seen >= rank)
            {
                return Math.Min(MiddleOf(i), this.Worst.TotalMilliseconds);
            }
        }

        return this.Worst.TotalMilliseconds;
    }

    /// <summary>Forgets everything counted.</summary>
    public void Clear()
    {
        Array.Clear(_buckets);
        this.Count = 0;
        this.Worst = TimeSpan.Zero;
        this.Over25 = 0;
        this.Over50 = 0;
        this.Over100 = 0;
        this.Over700 = 0;
    }

    private static int BucketOf(double milliseconds)
    {
        if (milliseconds < LinearBuckets)
        {
            return milliseconds > 0 ? (int)milliseconds : 0;
        }

        int step = (int)(Math.Log(milliseconds / LinearBuckets) / s_logGrowth);
        return LinearBuckets + Math.Min(step, s_geometricBuckets);
    }

    private static double MiddleOf(int bucket)
        => bucket < LinearBuckets
            ? bucket + 0.5
            : LinearBuckets * Math.Pow(Growth, bucket - LinearBuckets) * ((1 + Growth) / 2);
}
