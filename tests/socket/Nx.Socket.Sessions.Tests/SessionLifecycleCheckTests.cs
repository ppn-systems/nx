// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

/// <summary>A check asked for from outside, as on a return to the app.</summary>
public sealed class SessionLifecycleCheckTests
{
    private static readonly TimeSpan s_ms = TimeSpan.FromMilliseconds(1);

    [Fact]
    public async Task InAWaitOfSixtySeconds_TheAttemptFollowsWithoutClockTime_AndAFailureKeepsTheBackoff()
    {
        using SessionLifecycleHarness h = new(() => 1d);
        await WaitOfSixtySecondsAsync(h).ConfigureAwait(true);
        int connects = h.Transport.ConnectCalls;
        int timers = h.Time.TimersCreated;
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);

        Assert.True(h.Lifecycle.CheckNow());
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == connects + 1 && h.Time.TimersCreated > timers, "forced attempt").ConfigureAwait(true);

        // The wait after the failed attempt is as long as the back-off had grown, not the first one again.
        h.Time.Advance(ReconnectBackoff.MaxDelay - s_ms);
        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(connects + 1, h.Transport.ConnectCalls);
        h.Time.Advance(s_ms);
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "restored").ConfigureAwait(true);
    }

    [Fact]
    public async Task TenChecksWithinFiveSeconds_GiveOneAttempt()
    {
        using SessionLifecycleHarness h = new(() => 1d);
        await WaitOfSixtySecondsAsync(h).ConfigureAwait(true);
        int connects = h.Transport.ConnectCalls;
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);

        int accepted = 0;
        for (int i = 0; i < 10; i++)
        {
            accepted += h.Lifecycle.CheckNow() ? 1 : 0;
            await Spin.YieldManyAsync().ConfigureAwait(true);
            h.Time.Advance(TimeSpan.FromMilliseconds(400));
        }

        Assert.Equal(1, accepted);
        Assert.Equal(connects + 1, h.Transport.ConnectCalls);

        h.Time.Advance(SessionLifecycle.CheckSpacing - TimeSpan.FromSeconds(4));
        Assert.True(h.Lifecycle.CheckNow());
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == connects + 2, "second forced attempt").ConfigureAwait(true);
    }

    [Fact]
    public async Task ADeadLink_IsNoticedWithinTheLimit_AndTheAttemptFollowsAtOnce()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        TaskCompletionSource<bool> silent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Transport.Ping = () => silent.Task;
        int timers = h.Time.TimersCreated;

        try
        {
            Assert.True(h.Lifecycle.CheckNow());
            await Spin.UntilAsync(() => h.Transport.PingCalls == 1 && h.Time.TimersCreated > timers, "ping under way").ConfigureAwait(true);
            h.Time.Advance(SessionLifecycle.CheckLimit - s_ms);
            await Spin.YieldManyAsync().ConfigureAwait(true);
            Assert.Equal(SessionState.Connected, h.Lifecycle.State);
            Assert.Equal(0, h.Transport.AuthCalls);

            h.Time.Advance(s_ms);
            await Spin.UntilAsync(() => h.AuthenticatedCount == 2, "restored").ConfigureAwait(true);
            Assert.Equal([SessionState.Connected, SessionState.Reconnecting, SessionState.Connected], [.. h.States]);
        }
        finally
        {
            // A loop without the limit would never end, and disposing the harness would wait for it.
            _ = silent.TrySetResult(true);
        }
    }

    [Fact]
    public async Task AnAnsweredPingIsAProof_AndACheckAskedMeanwhileSendsNoSecondPing()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        TaskCompletionSource<bool> slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Transport.Ping = () => slow.Task;
        long proofs = h.Lifecycle.ConnectionProofs;

        try
        {
            Assert.True(h.Lifecycle.CheckNow());
            await Spin.UntilAsync(() => h.Transport.PingCalls == 1, "ping under way").ConfigureAwait(true);

            // The date moves past the spacing; the ping's own limit, on the running clock, does not.
            h.Time.DateChange = SessionLifecycle.CheckSpacing;
            Assert.True(h.Lifecycle.CheckNow());
            Assert.Equal(proofs, h.Lifecycle.ConnectionProofs);
            slow.SetResult(true);
            await Spin.UntilAsync(() => h.Lifecycle.ConnectionProofs == proofs + 1, "answered").ConfigureAwait(true);
            await Spin.YieldManyAsync().ConfigureAwait(true);

            Assert.Equal(1, h.Transport.PingCalls);
        }
        finally
        {
            _ = slow.TrySetResult(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APingThatFails_IsADrop_AndNeverEndsTheSession(bool throws)
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        h.Transport.Ping = () => throws ? Task.FromException<bool>(new IOException("ping")) : Task.FromResult(false);
        long proofs = h.Lifecycle.ConnectionProofs;

        Assert.True(h.Lifecycle.CheckNow());
        await Spin.UntilAsync(() => h.AuthenticatedCount == 2, "restored without clock time").ConfigureAwait(true);

        Assert.Equal(1, h.Transport.AuthCalls);
        Assert.Equal(0, h.EndedCount);
        Assert.Equal(0, h.Vault.Deletes);
        // The unanswered ping is no proof; the new sign-in is one.
        Assert.Equal(proofs + 1, h.Lifecycle.ConnectionProofs);
    }

    [Fact]
    public async Task ALiveLink_Stays_AndNothingIsAnnounced()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        int connects = h.Transport.ConnectCalls;

        // A desktop window looked at again and again.
        for (int i = 1; i <= 3; i++)
        {
            int timers = h.Time.TimersCreated;
            Assert.True(h.Lifecycle.CheckNow());
            await Spin.UntilAsync(() => h.Transport.PingCalls == i && h.Time.TimersCreated > timers, "ping " + i).ConfigureAwait(true);
            h.Time.Advance(SessionLifecycle.CheckSpacing);
        }

        Assert.Equal(connects, h.Transport.ConnectCalls);
        Assert.Equal(0, h.Transport.AuthCalls);
        Assert.Equal([SessionState.Connected], [.. h.States]);
    }

    [Fact]
    public async Task ARunningAttempt_StaysTheOnlyOne()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        Action release = h.Transport.HoldAuth();
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty, OpStatus.Unavailable));
        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 1, "attempt under way").ConfigureAwait(true);

        Assert.True(h.Lifecycle.CheckNow());
        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(1, h.Transport.ConnectCalls);

        // The attempt answered the check: its failure is followed by the ordinary wait.
        release();
        await Spin.UntilAsync(() => h.Time.TimersCreated >= 1, "back-off").ConfigureAwait(true);
        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(1, h.Transport.ConnectCalls);
    }

    [Fact]
    public async Task TheRunningClockStoodStill_TheDateSaysTheSpacingPassed()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        h.Time.StopRunningClock();
        Assert.True(h.Lifecycle.CheckNow());
        Assert.False(h.Lifecycle.CheckNow());

        h.Time.Advance(SessionLifecycle.CheckSpacing);

        Assert.True(h.Lifecycle.CheckNow());
    }

    [Fact]
    public async Task ARejectedSession_IsNotCheckedAgain()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty, OpStatus.Unauthorized));
        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.EndedCount == 1, "rejected").ConfigureAwait(true);

        await AssertNothingHappensAsync(h).ConfigureAwait(true);
    }

    [Fact]
    public async Task ASignedOutSession_IsNotChecked()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        await h.Lifecycle.SignOutAsync().ConfigureAwait(true);

        await AssertNothingHappensAsync(h).ConfigureAwait(true);
    }

    [Fact]
    public async Task AServerWhoseKeyChanged_IsNotAskedEarlier()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.ServerKeyMismatch);
        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Lifecycle.State == SessionState.ServerKeyChanged && h.Time.TimersCreated >= 1, "key changed").ConfigureAwait(true);

        await AssertNothingHappensAsync(h).ConfigureAwait(true);
    }

    private static async Task AssertNothingHappensAsync(SessionLifecycleHarness h)
    {
        int connects = h.Transport.ConnectCalls;

        Assert.False(h.Lifecycle.CheckNow());

        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(connects, h.Transport.ConnectCalls);
        Assert.Equal(0, h.Transport.PingCalls);
    }

    // Five failed attempts with the largest jitter: the loop now waits the longest it ever does.
    private static async Task WaitOfSixtySecondsAsync(SessionLifecycleHarness h)
    {
        await h.SeedAsync("stored").ConfigureAwait(true);
        for (int i = 0; i < 5; i++)
        {
            h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);
        }

        h.Lifecycle.Resume(TestData.Entry("stored"));
        for (int step = 0; step < 5; step++)
        {
            int attempts = step + 1;
            await Spin.UntilAsync(() => h.Transport.ConnectCalls == attempts && h.Time.TimersCreated == attempts, "wait " + attempts).ConfigureAwait(true);
            if (step < 4)
            {
                h.Time.Advance(ReconnectBackoff.CeilingFor(step));
            }
        }

        Assert.Equal(ReconnectBackoff.MaxDelay, ReconnectBackoff.CeilingFor(4));
    }
}
