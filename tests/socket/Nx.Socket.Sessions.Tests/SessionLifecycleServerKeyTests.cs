// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

/// <summary>A server that cannot prove the pinned key: its own state, no token sent, and it holds until a proof.</summary>
public sealed class SessionLifecycleServerKeyTests
{
    [Fact]
    public async Task AtRestore_AMismatchIsItsOwnState_AndNoTokenIsSent()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.ServerKeyMismatch);

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Time.TimersCreated == 1, "backoff").ConfigureAwait(true);

        Assert.Equal(SessionState.ServerKeyChanged, h.Lifecycle.State);
        Assert.Equal([SessionState.Reconnecting, SessionState.ServerKeyChanged], h.States);
        Assert.Equal(0, h.Transport.AuthCalls);
        Assert.Equal(0, h.Vault.Deletes);
        Assert.Equal(0, h.EndedCount);
        Assert.NotNull(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
    }

    [Fact]
    public async Task ANetworkFailureAfterAMismatch_KeepsTheState_AndTheRightServerEndsIt()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.ServerKeyMismatch);
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);
        h.Transport.EnqueueConnectFailure();

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await NextAttemptsAsync(h, 3).ConfigureAwait(true);

        // The attempts in between never showed "reconnecting" again.
        Assert.Equal([SessionState.Reconnecting, SessionState.ServerKeyChanged], h.States);
        Assert.Equal(0, h.Transport.AuthCalls);

        h.Time.Advance(ReconnectBackoff.MaxDelay);
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "restored").ConfigureAwait(true);

        Assert.Equal(SessionState.Connected, h.Lifecycle.State);
        Assert.Equal(["stored"], h.Transport.AuthTokens);
    }

    [Theory]
    [InlineData(TransportConnectStatus.VersionMismatch)]
    [InlineData(TransportConnectStatus.Connected)]
    [InlineData(TransportConnectStatus.ProvedUnanswered)]
    public async Task AProofAfterAMismatch_ReturnsToReconnecting_EvenWhenTheAttemptThenFails(TransportConnectStatus proof)
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.ServerKeyMismatch);
        h.Transport.EnqueueConnect(proof);
        h.Transport.EnqueueAuthFailure();

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await NextAttemptsAsync(h, 2).ConfigureAwait(true);

        Assert.Equal(SessionState.Reconnecting, h.Lifecycle.State);
    }

    [Fact]
    public async Task ARefusedHelloAfterAMismatch_ReturnsToReconnecting()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.ServerKeyMismatch);
        h.Transport.EnqueueConnectRefusal();

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await NextAttemptsAsync(h, 2).ConfigureAwait(true);

        Assert.Equal(SessionState.Reconnecting, h.Lifecycle.State);
        Assert.Equal(0, h.Transport.AuthCalls);
    }

    [Fact]
    public async Task AtReconnect_AMismatchIsItsOwnState_AndNoTokenIsSent()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.ServerKeyMismatch);

        h.Transport.IsConnectedValue = false;
        h.Time.Advance(ReconnectBackoff.MonitorInterval);
        await Spin.UntilAsync(() => h.Time.TimersCreated == 2, "delay after drop").ConfigureAwait(true);
        h.Time.Advance(ReconnectBackoff.MaxDelay);
        await Spin.UntilAsync(() => h.Time.TimersCreated == 3, "backoff").ConfigureAwait(true);

        Assert.Equal(SessionState.ServerKeyChanged, h.Lifecycle.State);
        Assert.Equal(0, h.Transport.AuthCalls);
        Assert.Equal(0, h.Vault.Deletes);
    }

    [Fact]
    public async Task APlainNetworkFailure_StaysReconnecting()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);
        h.Transport.EnqueueConnectFailure();

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await NextAttemptsAsync(h, 2).ConfigureAwait(true);

        Assert.Equal([SessionState.Reconnecting], h.States);
    }

    [Fact]
    public async Task APasswordSignIn_OnAMismatch_SaysSo_AndSendsNoPassword()
    {
        using SessionLifecycleHarness h = new();
        h.Transport.EnqueueConnect(TransportConnectStatus.ServerKeyMismatch);

        SessionSignInResult result = await h.Lifecycle.SignInAsync("acme", "member@example.test", "pw", "device").ConfigureAwait(true);

        Assert.Equal(SessionSignInStatus.ServerKeyChanged, result.Status);
        Assert.Equal(0, h.Transport.SignInCalls);
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
    }

    [Fact]
    public async Task ASignInAfterAMismatch_StartsClean()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.ServerKeyMismatch);
        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Time.TimersCreated == 1, "backoff").ConfigureAwait(true);

        SessionSignInResult result = await h.Lifecycle.SignInAsync("acme", "member@example.test", "pw", "device").ConfigureAwait(true);
        Assert.Equal(SessionSignInStatus.SignedIn, result.Status);
        await Spin.UntilAsync(() => h.Time.TimersCreated == 2, "monitor").ConfigureAwait(true);
        h.Transport.IsConnectedValue = false;
        h.Time.Advance(ReconnectBackoff.MonitorInterval);
        await Spin.UntilAsync(() => h.Time.TimersCreated == 3, "delay after drop").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);
        h.Time.Advance(ReconnectBackoff.MaxDelay);
        await Spin.UntilAsync(() => h.Time.TimersCreated == 4, "backoff").ConfigureAwait(true);

        // What the earlier server failed to prove says nothing about this sign-in.
        Assert.Equal(SessionState.Reconnecting, h.Lifecycle.State);
    }

    // Each attempt ends by registering its backoff timer; the last one is left waiting.
    private static async Task NextAttemptsAsync(SessionLifecycleHarness h, int attempts)
    {
        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            int expected = attempt;
            await Spin.UntilAsync(() => h.Time.TimersCreated == expected, "attempt " + expected).ConfigureAwait(true);
            if (attempt < attempts)
            {
                h.Time.Advance(ReconnectBackoff.MaxDelay);
            }
        }
    }
}
