// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

public sealed class TrackingTimeProviderTests
{
    [Fact]
    public void CountedTimer_IsAlreadyRegistered_SoAdvanceFromTheCountObserverFiresIt()
    {
        TrackingTimeProvider time = new();
        int fired = 0;

        // Simulates "another thread acts the instant the count is visible".
        time.OnTimerCounted = () => time.Advance(TimeSpan.FromSeconds(3));

        using ITimer timer = time.CreateTimer(_ => fired++, null, TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);

        Assert.Equal(1, fired);
        Assert.Equal(1, time.TimersCreated);
    }
}
