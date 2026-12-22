// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

public sealed class ReconnectBackoffTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void DelayFor_JitterBounds_AreMinDelayAndCeiling(int attempt)
    {
        TimeSpan ceiling = ReconnectBackoff.CeilingFor(attempt);
        double midpoint = (ReconnectBackoff.MinDelay.TotalSeconds + ceiling.TotalSeconds) / 2d;

        Assert.Equal(ReconnectBackoff.MinDelay, ReconnectBackoff.DelayFor(attempt, 0));
        Assert.Equal(ceiling, ReconnectBackoff.DelayFor(attempt, 1));
        Assert.Equal(midpoint, ReconnectBackoff.DelayFor(attempt, 0.5).TotalSeconds, 6);
        Assert.Equal(ReconnectBackoff.DelayFor(attempt, 0), ReconnectBackoff.DelayFor(attempt, -3));
        Assert.Equal(ReconnectBackoff.DelayFor(attempt, 1), ReconnectBackoff.DelayFor(attempt, 7));
        Assert.Equal(ReconnectBackoff.DelayFor(attempt, 0.5), ReconnectBackoff.DelayFor(attempt, double.NaN));
    }

    [Fact]
    public void CeilingFor_Doubles_FromFirstWindow_AndCapsAtMaxDelay()
    {
        double[] expected = [4, 8, 16, 32, 60, 60];
        for (int a = 0; a < expected.Length; a++)
        {
            Assert.Equal(TimeSpan.FromSeconds(expected[a]), ReconnectBackoff.CeilingFor(a));
        }

        Assert.Equal(ReconnectBackoff.MaxDelay, ReconnectBackoff.CeilingFor(1000));
        Assert.Equal(ReconnectBackoff.FirstWindow, ReconnectBackoff.CeilingFor(-4));
        for (int a = -10; a <= 2000; a++)
        {
            TimeSpan c = ReconnectBackoff.CeilingFor(a);
            Assert.True(c <= ReconnectBackoff.MaxDelay);
            Assert.True(c >= ReconnectBackoff.FirstWindow);
        }
    }

    [Fact]
    public void DelayFor_IsNeverBelowMinDelay_ForAnyAttemptAndJitter()
    {
        double[] jitters = [-1, 0, 1e-12, 0.25, 0.5, 0.999, 1, 7, double.NaN, double.PositiveInfinity, double.NegativeInfinity];
        for (int a = -3; a <= 2000; a++)
        {
            foreach (double j in jitters)
            {
                TimeSpan d = ReconnectBackoff.DelayFor(a, j);
                Assert.True(d >= ReconnectBackoff.MinDelay, $"attempt {a} jitter {j}");
                Assert.True(d <= ReconnectBackoff.MaxDelay, $"attempt {a} jitter {j}");
            }
        }
    }

    [Fact]
    public void Constants_HaveTheDocumentedValues()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), ReconnectBackoff.MinDelay);
        Assert.Equal(TimeSpan.FromSeconds(4), ReconnectBackoff.FirstWindow);
        Assert.Equal(TimeSpan.FromSeconds(60), ReconnectBackoff.MaxDelay);
        Assert.Equal(TimeSpan.FromSeconds(30), ReconnectBackoff.StableUptime);
        Assert.Equal(TimeSpan.FromSeconds(3), ReconnectBackoff.MonitorInterval);
    }
}
