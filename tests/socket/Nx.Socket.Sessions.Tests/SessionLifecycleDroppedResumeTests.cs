// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

/// <summary>The socket client cancels a pending request when the connection drops; a resume must survive that.</summary>
public sealed class SessionLifecycleDroppedResumeTests
{
    private static readonly TimeSpan s_ms = TimeSpan.FromMilliseconds(1);

    [Fact]
    public async Task DropWhileResumeIsPending_NextAttemptRestoresTheSession()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        TaskCompletionSource<SessionAuthReply> pending = h.Transport.EnqueuePendingAuth();

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 1, "resume pending").ConfigureAwait(true);
        h.Transport.IsConnectedValue = false;
        Assert.True(pending.TrySetCanceled());

        await Spin.UntilAsync(() => h.Time.TimersCreated == 1, "backoff").ConfigureAwait(true);
        Assert.Equal(SessionState.Reconnecting, h.Lifecycle.State);
        Assert.Equal(0, h.Vault.Deletes);
        h.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "restored").ConfigureAwait(true);

        Assert.Equal(["stored", "stored"], [.. h.Transport.AuthTokens]);
        Assert.Equal(SessionState.Connected, h.Lifecycle.State);
        Assert.Equal(0, h.EndedCount);
    }

    [Fact]
    public async Task DropWhileConnecting_NextAttemptRestoresTheSession()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnectCancelled();

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 1 && h.Time.TimersCreated == 1, "backoff").ConfigureAwait(true);
        h.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5));

        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "restored").ConfigureAwait(true);
        Assert.Equal(0, h.Vault.Deletes);
    }

    [Fact]
    public async Task RepeatedDrops_FollowTheBackoff()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        TaskCompletionSource<SessionAuthReply>[] pending =
            [h.Transport.EnqueuePendingAuth(), h.Transport.EnqueuePendingAuth(), h.Transport.EnqueuePendingAuth()];

        h.Lifecycle.Resume(TestData.Entry("stored"));
        for (int step = 0; step < pending.Length; step++)
        {
            int attempts = step + 1;
            await Spin.UntilAsync(() => h.Transport.AuthCalls == attempts, "attempt " + attempts).ConfigureAwait(true);
            Assert.True(pending[step].TrySetCanceled());
            await Spin.UntilAsync(() => h.Time.TimersCreated == attempts, "backoff " + attempts).ConfigureAwait(true);

            h.Time.Advance(ReconnectBackoff.DelayFor(step, 0.5) - s_ms);
            await Spin.YieldManyAsync().ConfigureAwait(true);
            Assert.Equal(attempts, h.Transport.AuthCalls);
            h.Time.Advance(s_ms);
        }

        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "restored").ConfigureAwait(true);
        Assert.Equal(0, h.Vault.Deletes);
    }

    [Theory]
    [InlineData("sign-out")]
    [InlineData("revocation")]
    [InlineData("disposal")]
    public async Task StoppingWhileResumeIsPending_EndsTheLoop(string how)
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        _ = h.Transport.EnqueuePendingAuth();
        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 1, "resume pending").ConfigureAwait(true);

        switch (how)
        {
            case "sign-out":
                await h.Lifecycle.SignOutAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                break;
            case "revocation":
                h.Transport.RaiseRevoked();
                await Spin.UntilAsync(() => h.Lifecycle.State == SessionState.SignedOut, "revoked").ConfigureAwait(true);
                break;
            default:
                await h.Lifecycle.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                break;
        }

        h.Time.Advance(TimeSpan.FromMinutes(10));
        await Spin.YieldManyAsync().ConfigureAwait(true);

        Assert.Equal(1, h.Transport.AuthCalls);
        Assert.Equal(1, h.Transport.ConnectCalls);
        Assert.Equal(0, h.Time.TimersCreated);
    }
}
