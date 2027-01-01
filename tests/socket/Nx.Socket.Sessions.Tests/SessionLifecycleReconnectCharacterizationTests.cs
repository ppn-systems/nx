// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

/// <summary>Reconnect behaviour that must hold both before and after the backoff policy change.</summary>
public sealed class SessionLifecycleReconnectCharacterizationTests
{
    [Fact]
    public async Task SignOut_DuringBackoffDelay_StopsRetrying()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 1 && h.Time.TimersCreated == 1, "first attempt").ConfigureAwait(true);

        await h.Lifecycle.SignOutAsync().ConfigureAwait(true);
        h.Time.Advance(TimeSpan.FromSeconds(60));
        await Spin.YieldManyAsync().ConfigureAwait(true);

        Assert.Equal(1, h.Transport.ConnectCalls);
    }

    [Fact]
    public async Task Dispose_DuringBackoffDelay_StopsRetrying()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 1 && h.Time.TimersCreated == 1, "first attempt").ConfigureAwait(true);

        await h.Lifecycle.DisposeAsync().ConfigureAwait(true);
        h.Time.Advance(TimeSpan.FromSeconds(60));
        await Spin.YieldManyAsync().ConfigureAwait(true);

        Assert.Equal(1, h.Transport.ConnectCalls);
    }
}
