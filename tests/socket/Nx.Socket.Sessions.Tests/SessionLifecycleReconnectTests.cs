// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

public sealed class SessionLifecycleReconnectTests
{
    private static readonly TimeSpan s_monitor = ReconnectBackoff.MonitorInterval;
    private static readonly TimeSpan s_ms = TimeSpan.FromMilliseconds(1);

    [Fact]
    public async Task Drop_FirstAttempt_IsNotBeforeMinDelay_AndNeverImmediate()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        int connects = h.Transport.ConnectCalls;

        h.Transport.IsConnectedValue = false;
        h.Time.Advance(s_monitor);
        await Spin.UntilAsync(() => h.Time.TimersCreated >= 2, "delay after drop").ConfigureAwait(true);

        Assert.Equal(0, h.Transport.AuthCalls);
        Assert.Equal(connects, h.Transport.ConnectCalls);
        Assert.Equal(SessionState.Reconnecting, h.Lifecycle.State);
        Assert.Equal([SessionState.Connected, SessionState.Reconnecting], [.. h.States]);

        TimeSpan delay = ReconnectBackoff.DelayFor(0, 0.5);
        Assert.True(delay >= ReconnectBackoff.MinDelay);
        h.Time.Advance(delay - s_ms);
        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(0, h.Transport.AuthCalls);
        Assert.Equal(connects, h.Transport.ConnectCalls);

        h.Time.Advance(s_ms);
        await Spin.UntilAsync(() => h.AuthenticatedCount == 2, "restored").ConfigureAwait(true);
        Assert.Equal(1, h.Transport.AuthCalls);
    }

    [Fact]
    public async Task Drop_WithJitterZeroAndOne_AttemptsAtMinDelayAndAtFirstWindow()
    {
        foreach ((double jitter, TimeSpan wait) in new[] { (0d, ReconnectBackoff.MinDelay), (1d, ReconnectBackoff.FirstWindow) })
        {
            using SessionLifecycleHarness h = new(() => jitter);
            await h.SignInAsync().ConfigureAwait(true);

            h.Transport.IsConnectedValue = false;
            h.Time.Advance(s_monitor);
            await Spin.UntilAsync(() => h.Time.TimersCreated >= 2, "delay after drop").ConfigureAwait(true);

            h.Time.Advance(wait - s_ms);
            await Spin.YieldManyAsync().ConfigureAwait(true);
            Assert.Equal(0, h.Transport.AuthCalls);

            h.Time.Advance(s_ms);
            await Spin.UntilAsync(() => h.Transport.AuthCalls == 1, "attempt at " + wait).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task FlappingResume_RestoredThenDroppedQuickly_EscalatesInsteadOfResetting()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1 && h.Time.TimersCreated >= 1, "restored").ConfigureAwait(true);

        // The first drop after the cold start waits step 0, the second (still unstable) must wait step 1.
        await this.DropAndWaitAsync(h, TimeSpan.FromSeconds(1), attemptStep: 0, expectedAuth: 2).ConfigureAwait(true);
        await this.DropAndWaitAsync(h, ReconnectBackoff.StableUptime - s_monitor - TimeSpan.FromSeconds(1), attemptStep: 1, expectedAuth: 3).ConfigureAwait(true);
    }

    [Fact]
    public async Task StableResume_DroppedAfterStableUptime_StartsAgainFromTheFirstWindow()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1 && h.Time.TimersCreated >= 1, "restored").ConfigureAwait(true);

        await this.DropAndWaitAsync(h, TimeSpan.FromSeconds(1), attemptStep: 0, expectedAuth: 2).ConfigureAwait(true);
        await this.DropAndWaitAsync(h, ReconnectBackoff.StableUptime - s_monitor, attemptStep: 0, expectedAuth: 3).ConfigureAwait(true);
    }

    [Fact]
    public async Task TransientReplies_RateLimitedUnavailableFault_EscalateTheBackoff()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty, OpStatus.RateLimited));
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty, OpStatus.Unavailable));
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty, OpStatus.Fault));

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 1 && h.Time.TimersCreated == 1, "attempt 1").ConfigureAwait(true);

        for (int step = 0; step < 3; step++)
        {
            // The backoff timer for the failed attempt must be registered before time moves; advancing earlier
            // skips it and the next attempt never fires.
            int timers = step + 1;
            await Spin.UntilAsync(() => h.Time.TimersCreated == timers, "backoff timer " + timers).ConfigureAwait(true);
            TimeSpan delay = ReconnectBackoff.DelayFor(step, 0.5);
            h.Time.Advance(delay - s_ms);
            await Spin.YieldManyAsync().ConfigureAwait(true);
            Assert.Equal(step + 1, h.Transport.AuthCalls);

            h.Time.Advance(s_ms);
            int expected = step + 2;
            await Spin.UntilAsync(() => h.Transport.AuthCalls == expected, "attempt " + expected).ConfigureAwait(true);
        }

        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "restored").ConfigureAwait(true);
        Assert.Equal(0, h.Vault.Deletes);
        Assert.Equal(0, h.EndedCount);
    }

    [Fact]
    public async Task Cap_IsRespected_ForManyFailedAttempts()
    {
        using SessionLifecycleHarness h = new(() => 1d);
        await h.SeedAsync("stored").ConfigureAwait(true);
        for (int i = 0; i < 14; i++)
        {
            h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);
        }

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 1 && h.Time.TimersCreated == 1, "attempt 1").ConfigureAwait(true);

        for (int step = 0; step < 12; step++)
        {
            h.Time.Advance(ReconnectBackoff.MaxDelay);
            int expected = step + 2;
            await Spin.UntilAsync(() => h.Transport.ConnectCalls == expected && h.Time.TimersCreated == expected, "attempt " + expected).ConfigureAwait(true);
        }

        Assert.Equal(13, h.Transport.ConnectCalls);
    }

    [Fact]
    public async Task StateIsReconnecting_WhileWaitingAfterADrop_AndSignOutWins()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        int connects = h.Transport.ConnectCalls;

        h.Transport.IsConnectedValue = false;
        h.Time.Advance(s_monitor);
        await Spin.UntilAsync(() => h.Time.TimersCreated >= 2, "delay after drop").ConfigureAwait(true);
        Assert.Equal(SessionState.Reconnecting, h.Lifecycle.State);

        await h.Lifecycle.SignOutAsync().ConfigureAwait(true);
        h.Time.Advance(TimeSpan.FromSeconds(60));
        await Spin.YieldManyAsync().ConfigureAwait(true);

        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
        Assert.Equal(0, h.Transport.AuthCalls);
        Assert.Equal(connects, h.Transport.ConnectCalls);
        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        Assert.Equal(SessionState.SignedOut, h.States.Last());
    }

    // The drop is noticed one monitor tick after the uptime passes, so the measured uptime is uptime + one tick.
    private async Task DropAndWaitAsync(SessionLifecycleHarness h, TimeSpan uptime, int attemptStep, int expectedAuth)
    {
        int timers = h.Time.TimersCreated;
        h.Time.Advance(uptime);
        await Spin.YieldManyAsync().ConfigureAwait(true);
        timers = Math.Max(timers, h.Time.TimersCreated);

        h.Transport.IsConnectedValue = false;
        await Spin.UntilAsync(() => h.Time.TimersCreated >= timers, "monitor timer").ConfigureAwait(true);
        h.Time.Advance(s_monitor);
        await Spin.UntilAsync(() => h.Lifecycle.State == SessionState.Reconnecting, "reconnecting after drop").ConfigureAwait(true);
        await Spin.UntilAsync(() => h.Time.TimersCreated > timers, "delay after drop").ConfigureAwait(true);

        TimeSpan delay = ReconnectBackoff.DelayFor(attemptStep, 0.5);
        h.Time.Advance(delay - s_ms);
        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(expectedAuth - 1, h.Transport.AuthCalls);

        h.Time.Advance(s_ms);
        await Spin.UntilAsync(() => h.AuthenticatedCount == expectedAuth, "restored " + expectedAuth).ConfigureAwait(true);
    }
}
