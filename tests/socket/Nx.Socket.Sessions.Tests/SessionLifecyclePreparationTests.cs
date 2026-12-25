// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

/// <summary>A sign-in that stops between the server's yes and the stored token leaves no server session behind.</summary>
public sealed class SessionLifecyclePreparationTests
{
    [Fact]
    public async Task ACancelledPreparation_SignsTheNewSessionOut_OnATokenOfItsOwn()
    {
        FakeSessionTransport transport = new();
        TrackingTimeProvider time = new();
        using CancellationTokenSource member = new();
        SessionLifecycle lifecycle = Lifecycle(transport, time, async ct =>
        {
            await member.CancelAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        });
        await using ConfiguredAsyncDisposable disposal = lifecycle.ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SignIn(lifecycle, member.Token)).ConfigureAwait(true);

        Assert.Equal(1, transport.SignOutCalls);
        Assert.False(transport.SignOutStartedCancelled);
        Assert.Null(lifecycle.Principal);
    }

    [Fact]
    public async Task AnyOtherFailure_SignsOutToo_AndReachesTheCaller()
    {
        FakeSessionTransport transport = new();
        SessionLifecycle lifecycle = Lifecycle(transport, new TrackingTimeProvider(), static _ => throw new InvalidOperationException("boom"));
        await using ConfiguredAsyncDisposable disposal = lifecycle.ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => SignIn(lifecycle, CancellationToken.None)).ConfigureAwait(true);

        Assert.Equal(1, transport.SignOutCalls);
    }

    [Fact]
    public async Task AServerThatDoesNotAnswerTheSignOut_IsNotWaitedForLong()
    {
        FakeSessionTransport transport = new() { SignOutWaitsForItsToken = true };
        TrackingTimeProvider time = new();
        SessionLifecycle lifecycle = Lifecycle(transport, time, static _ => throw new InvalidOperationException("boom"));
        await using ConfiguredAsyncDisposable disposal = lifecycle.ConfigureAwait(true);

        Task<SessionSignInResult> signIn = SignIn(lifecycle, CancellationToken.None);
        await Spin.UntilAsync(() => transport.SignOutCalls == 1, "sign-out").ConfigureAwait(true);
        Assert.False(signIn.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(5));

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => signIn.WaitAsync(TimeSpan.FromSeconds(30))).ConfigureAwait(true);
    }

    private static SessionLifecycle Lifecycle(FakeSessionTransport transport, TimeProvider time, Func<CancellationToken, Task> prepare)
        => new(transport, new RecordingVault(transport), TestData.Server, time, () => 0.5, prepare);

    private static Task<SessionSignInResult> SignIn(SessionLifecycle lifecycle, CancellationToken ct)
        => lifecycle.SignInAsync("acme", "member@example.test", "pw", "device", ct);
}
