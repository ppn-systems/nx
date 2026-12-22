// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

/// <summary>Reconnect behaviour that must hold both before and after the backoff policy change.</summary>
public sealed class SessionLifecycleReconnectCharacterizationTests
{
    [Fact]
    public async Task Resume_ColdStart_FirstAttemptIsImmediate()
    {
        using Harness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 1 && h.Time.TimersCreated == 1, "first attempt without any advance").ConfigureAwait(true);

        Assert.Equal(1, h.Transport.ConnectCalls);
    }

    [Fact]
    public async Task Resume_UnreachableOnce_RetriesOnlyAfterTheBackoffDelay()
    {
        using Harness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 1 && h.Time.TimersCreated == 1, "first attempt").ConfigureAwait(true);

        TimeSpan delay = ReconnectBackoff.DelayFor(0, 0.5);
        h.Time.Advance(delay - TimeSpan.FromMilliseconds(1));
        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(1, h.Transport.ConnectCalls);

        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 2, "second attempt").ConfigureAwait(true);
    }

    [Fact]
    public async Task Resume_TransientReply_BacksOffAndKeepsToken()
    {
        using Harness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty, OpStatus.RateLimited));
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty, OpStatus.Unavailable));

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 1 && h.Time.TimersCreated == 1, "first attempt").ConfigureAwait(true);

        h.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5) - TimeSpan.FromMilliseconds(1));
        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(1, h.Transport.AuthCalls);

        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 2 && h.Time.TimersCreated == 2, "second attempt").ConfigureAwait(true);

        h.Time.Advance(ReconnectBackoff.DelayFor(1, 0.5) - TimeSpan.FromMilliseconds(1));
        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(2, h.Transport.AuthCalls);

        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "third attempt succeeds").ConfigureAwait(true);

        Assert.Equal(0, h.Vault.Deletes);
        Assert.Equal(0, h.EndedCount);
    }

    [Fact]
    public async Task Resume_Unauthorized_EndsWithoutRetry()
    {
        using Harness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty, OpStatus.Unauthorized, IdentityAuthFailure.SessionExpired));

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.EndedCount == 1, "ended").ConfigureAwait(true);
        int connects = h.Transport.ConnectCalls;

        h.Time.Advance(TimeSpan.FromSeconds(60));
        await Spin.YieldManyAsync().ConfigureAwait(true);

        Assert.Equal(1, h.EndedCount);
        Assert.Equal(connects, h.Transport.ConnectCalls);
    }

    [Fact]
    public async Task SignOut_DuringBackoffDelay_StopsRetrying()
    {
        using Harness h = new();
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
        using Harness h = new();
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
