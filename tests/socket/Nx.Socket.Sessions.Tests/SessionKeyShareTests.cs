// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

/// <summary>The server's value is asked for, and believed, only on an authenticated connection.</summary>
public sealed class SessionKeyShareTests
{
    private static readonly byte[] s_value = [1, 2, 3];

    [Fact]
    public async Task BeforeASignIn_NothingIsAsked()
    {
        using SessionLifecycleHarness harness = new();

        KeyShareReply reply = await harness.Lifecycle.RequestKeyShareAsync().ConfigureAwait(true);

        Assert.Equal(KeyShareStatus.TryAgain, reply.Status);
        Assert.False(harness.Lifecycle.HasAuthenticatedConnection);
        Assert.Equal(0, harness.Transport.KeyShareCalls);
    }

    [Fact]
    public async Task SignedIn_TheAnswerIsPassedOn_AndALostConnectionIsNoRefusal()
    {
        using SessionLifecycleHarness harness = new();
        await harness.SignInAsync().ConfigureAwait(true);
        Assert.True(harness.Lifecycle.HasAuthenticatedConnection);
        harness.Transport.EnqueueKeyShare(new KeyShareReply(KeyShareStatus.Received, s_value));
        harness.Transport.EnqueueKeyShare(new KeyShareReply(KeyShareStatus.Refused, []));
        harness.Transport.EnqueueKeyShareFailure();

        Assert.Equal(s_value, (await harness.Lifecycle.RequestKeyShareAsync().ConfigureAwait(true)).Value);
        Assert.Equal(KeyShareStatus.Refused, (await harness.Lifecycle.RequestKeyShareAsync().ConfigureAwait(true)).Status);
        Assert.Equal(KeyShareStatus.TryAgain, (await harness.Lifecycle.RequestKeyShareAsync().ConfigureAwait(true)).Status);

        harness.Transport.IsConnectedValue = false;
        Assert.False(harness.Lifecycle.HasAuthenticatedConnection);
        Assert.Equal(KeyShareStatus.TryAgain, (await harness.Lifecycle.RequestKeyShareAsync().ConfigureAwait(true)).Status);
        Assert.Equal(3, harness.Transport.KeyShareCalls);
    }

    [Fact]
    public async Task ARefusalOfAConnectionThatDroppedMeanwhile_IsNoRefusal()
    {
        using SessionLifecycleHarness harness = new();
        await harness.SignInAsync().ConfigureAwait(true);
        harness.Transport.EnqueueKeyShare(new KeyShareReply(KeyShareStatus.Refused, []));
        harness.Transport.OnKeyShare = () => harness.Transport.IsConnectedValue = false;

        KeyShareReply reply = await harness.Lifecycle.RequestKeyShareAsync().ConfigureAwait(true);

        Assert.Equal(1, harness.Transport.KeyShareCalls);
        Assert.Equal(KeyShareStatus.TryAgain, reply.Status);
    }
}
