// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Xunit;

namespace Nx.Client.Sessions.Tests;

public sealed class ReconnectBackoffTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(5, 30)]
    public void DelayFor_JitterBounds_Are80To120Percent(int attempt, double baseSeconds)
    {
        Assert.Equal(baseSeconds * 0.8, ReconnectBackoff.DelayFor(attempt, 0).TotalSeconds, 6);
        Assert.Equal(baseSeconds * 1.2, ReconnectBackoff.DelayFor(attempt, 1).TotalSeconds, 6);
        Assert.Equal(baseSeconds, ReconnectBackoff.DelayFor(attempt, 0.5).TotalSeconds, 6);
        Assert.Equal(ReconnectBackoff.DelayFor(attempt, 0), ReconnectBackoff.DelayFor(attempt, -3));
        Assert.Equal(ReconnectBackoff.DelayFor(attempt, 1), ReconnectBackoff.DelayFor(attempt, 7));
    }

    [Fact]
    public void DelayFor_CapsAt30Seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), ReconnectBackoff.DelayFor(5, 0.5));
        Assert.Equal(TimeSpan.FromSeconds(30), ReconnectBackoff.DelayFor(6, 0.5));
        Assert.Equal(TimeSpan.FromSeconds(30), ReconnectBackoff.DelayFor(1000, 0.5));
        Assert.Equal(TimeSpan.FromSeconds(1), ReconnectBackoff.DelayFor(-4, 0.5));
        Assert.Equal(TimeSpan.FromSeconds(3), ReconnectBackoff.MonitorInterval);
    }
}
