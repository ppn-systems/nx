// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Host.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Unit tests of the pure inbound retry schedule.</summary>
public sealed class InboundRetryPolicyTests
{
    [Fact]
    public void DelayAfterAttempt_FollowsTheDefaultSchedule()
    {
        int[] expectedSeconds = [30, 60, 120, 240, 480, 960, 1800, 1800];
        for (int attempt = 1; attempt <= expectedSeconds.Length; attempt++)
        {
            Assert.Equal(TimeSpan.FromSeconds(expectedSeconds[attempt - 1]), InboundRetryPolicy.Default.DelayAfterAttempt(attempt));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(50)]
    [InlineData(1000)]
    [InlineData(short.MaxValue)]
    public void DelayAfterAttempt_NeverExceedsTheCapOrOverflows(int attempt)
    {
        TimeSpan delay = InboundRetryPolicy.Default.DelayAfterAttempt(attempt);

        Assert.True(delay > TimeSpan.Zero);
        Assert.True(delay <= InboundRetryPolicy.Default.MaxDelay);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void DelayAfterAttempt_ZeroOrNegative_Throws(int attempt)
        => _ = Assert.Throws<ArgumentOutOfRangeException>(() => InboundRetryPolicy.Default.DelayAfterAttempt(attempt));

    [Fact]
    public void IsExhaustedAfterFailure_IsTrueFromTheMaxAttempt()
    {
        Assert.False(InboundRetryPolicy.Default.IsExhaustedAfterFailure(49));
        Assert.True(InboundRetryPolicy.Default.IsExhaustedAfterFailure(50));
    }

    [Fact]
    public void IsAlreadyExhausted_IsTrueOnlyAboveTheMaxAttempt()
    {
        Assert.False(InboundRetryPolicy.Default.IsAlreadyExhausted(50));
        Assert.True(InboundRetryPolicy.Default.IsAlreadyExhausted(51));
    }

    [Fact]
    public void Constructor_RejectsNonPositiveBaseDelayAndCapBelowBase()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new InboundRetryPolicy(TimeSpan.Zero, TimeSpan.FromMinutes(1), 5));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new InboundRetryPolicy(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5), 5));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new InboundRetryPolicy(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), 0));
    }

    [Fact]
    public void TotalScheduledTime_OfTheDefaultPolicy_IsAboutTwentyTwoAndAHalfHours()
    {
        TimeSpan total = TimeSpan.Zero;
        for (int attempt = 1; attempt < InboundRetryPolicy.Default.MaxAttempts; attempt++)
        {
            total += InboundRetryPolicy.Default.DelayAfterAttempt(attempt);
        }

        Assert.InRange(total.TotalHours, 21, 24);
    }
}
