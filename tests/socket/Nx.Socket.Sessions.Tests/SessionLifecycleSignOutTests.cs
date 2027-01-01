// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

/// <summary>A sign-out removes the token of its own session, whatever happens around it, and no other.</summary>
public sealed class SessionLifecycleSignOutTests
{
    [Fact]
    public async Task SendThatNeverEnds_AndACancelledWait_StillRemoveTheToken()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        h.Transport.HangSignOut = true;
        using CancellationTokenSource limit = new();

        Task signOut = h.Lifecycle.SignOutAsync(limit.Token);
        await Spin.UntilAsync(() => h.Transport.SignOutCalls == 1, "sign-out sent").ConfigureAwait(true);
        await limit.CancelAsync().ConfigureAwait(true);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signOut).ConfigureAwait(true);

        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
        Assert.Null(h.Lifecycle.Principal);
    }

    [Fact]
    public async Task TokenCancelledBeforeTheCall_StillRemovesTheToken()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => h.Lifecycle.SignOutAsync(new CancellationToken(canceled: true))).ConfigureAwait(true);

        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
    }

    [Fact]
    public async Task CancelledWhileWaitingForARunningAttempt_RemovesTheToken_AndTheAttemptStoresNothingAfterwards()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("tok-stored").ConfigureAwait(true);
        h.Transport.AuthIgnoresCancellation = true;
        Action release = h.Transport.HoldAuth();
        h.Lifecycle.Resume(TestData.Entry("tok-stored"));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 1, "attempt holds the gate").ConfigureAwait(true);
        using CancellationTokenSource limit = new();

        try
        {
            Task signOut = h.Lifecycle.SignOutAsync(limit.Token);
            await limit.CancelAsync().ConfigureAwait(true);
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signOut).ConfigureAwait(true);
            Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        }
        finally
        {
            // Released whatever happened above: disposal waits for the held call.
            release();
        }

        await h.Lifecycle.DisposeAsync().ConfigureAwait(true);

        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
        Assert.Equal(0, h.AuthenticatedCount);
    }

    [Fact]
    public async Task SignOutDuringTheWriteOfARotatedToken_LeavesNothingStored()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("tok-stored").ConfigureAwait(true);
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Vault.HoldWrites = hold;
        h.Lifecycle.Resume(TestData.Entry("tok-stored"));
        await h.Vault.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        using CancellationTokenSource limit = new();

        try
        {
            Task signOut = h.Lifecycle.SignOutAsync(limit.Token);
            await limit.CancelAsync().ConfigureAwait(true);
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signOut).ConfigureAwait(true);
        }
        finally
        {
            hold.SetResult();
        }

        await h.Lifecycle.DisposeAsync().ConfigureAwait(true);

        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
    }

    [Fact]
    public async Task LateSignOutOfAnOlderSession_KeepsTheTokenOfTheNewerSignIn()
    {
        using SessionLifecycleHarness older = new();
        await older.SignInAsync().ConfigureAwait(true);
        // The server gives every password sign-in a device session of its own.
        older.Transport.EnqueueSignIn(TestData.Reply("tok-newer") with { DeviceSessionId = Guid.NewGuid() });
        SessionLifecycle newer = new(older.Transport, older.Vault, TestData.Server, older.Time, () => 0.5);
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable disposal = newer.ConfigureAwait(true);
        _ = await newer.SignInAsync("Acme", "member@example.test", "pw", "device").ConfigureAwait(true);

        await older.Lifecycle.SignOutAsync().ConfigureAwait(true);

        Assert.Equal("tok-newer", (await older.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))?.Token);
    }

    [Fact]
    public async Task RevocationOfAnOlderSession_KeepsTheTokenAnotherSessionStored()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        await h.Vault.WriteAsync(TestData.Entry("tok-newer")).ConfigureAwait(true);

        h.Transport.RaiseRevoked();
        await Spin.UntilAsync(() => h.EndedCount == 1, "ended").ConfigureAwait(true);

        Assert.Equal("tok-newer", (await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))?.Token);
    }

    [Fact]
    public async Task SignInThatCouldNotBeStored_StillRemovesTheEntryItShouldHaveReplaced()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("tok-earlier").ConfigureAwait(true);
        h.Vault.FailWrites = true;
        await h.SignInAsync().ConfigureAwait(true);

        await h.Lifecycle.SignOutAsync().ConfigureAwait(true);

        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
    }

    [Fact]
    public async Task ForgetToken_RemovesTheTokenAndLeavesTheConnectionForWhatFollows()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);

        await h.Lifecycle.ForgetTokenAsync().ConfigureAwait(true);

        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        Assert.Equal(0, h.Transport.SignOutCalls);
        Assert.Equal(SessionState.Connected, h.Lifecycle.State);

        await h.Lifecycle.SignOutAsync().ConfigureAwait(true);
        Assert.Equal(1, h.Transport.SignOutCalls);
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
    }

    [Fact]
    public async Task TokenRotatedByAnotherInstanceOfTheSameSession_IsRemovedOnSignOut()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        SessionVaultEntry mine = (await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))!;
        await h.Vault.WriteAsync(mine with { Token = "tok-rotated-elsewhere" }).ConfigureAwait(true);

        await h.Lifecycle.SignOutAsync().ConfigureAwait(true);

        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReconnectAfterAnotherSignInStoredItsToken_NeitherUsesNorOverwritesNorRemovesIt()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        SessionVaultEntry newer = TestData.Entry("tok-newer") with { DeviceSessionId = Guid.NewGuid() };
        await h.Vault.WriteAsync(newer).ConfigureAwait(true);

        h.Transport.IsConnectedValue = false;
        h.Time.Advance(ReconnectBackoff.MonitorInterval);
        await Spin.UntilAsync(() => h.Time.TimersCreated >= 2, "backoff delay").ConfigureAwait(true);
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 2 && h.Time.TimersCreated >= 3, "reconnected").ConfigureAwait(true);
        await h.Lifecycle.SignOutAsync().ConfigureAwait(true);

        Assert.Equal(["tok-1"], [.. h.Transport.AuthTokens]);
        Assert.Equal(newer, await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
    }

    [Fact]
    public async Task EntryRemovedByTheSignOutUnderARunningAttempt_RaisesNoEnded()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("tok-stored").ConfigureAwait(true);
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Vault.BeforeNextRead = async () =>
        {
            await h.Lifecycle.ForgetTokenAsync().ConfigureAwait(false);
            _ = read.TrySetResult();
        };

        h.Lifecycle.Resume(TestData.Entry("tok-stored"));
        await read.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await h.Lifecycle.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(0, h.EndedCount);
        Assert.Equal(0, h.Transport.AuthCalls);
    }
}
