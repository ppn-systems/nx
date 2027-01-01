// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

public sealed class SessionLifecycleTests
{
    private static readonly TimeSpan s_monitor = ReconnectBackoff.MonitorInterval;

    [Fact]
    public async Task SignIn_Ok_StoresTokenAndBecomesConnected()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);

        SessionVaultEntry? stored = await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true);
        Assert.NotNull(stored);
        Assert.Equal("tok-1", stored.Token);
        Assert.Equal("member@example.test", stored.Email);
        Assert.Equal(TestData.Server.HostKey, stored.HostKey);
        Assert.Equal(SessionState.Connected, h.Lifecycle.State);
        Assert.Equal(TestData.MemberId, h.Lifecycle.Principal!.MemberId);
        Assert.Equal(1, h.AuthenticatedCount);
        Assert.Equal([SessionState.Connected], [.. h.States]);
        Assert.Equal(0, h.EndedCount);
    }

    [Fact]
    public async Task SignIn_UsesTheVaultDeviceId_AndTheSameIdOnRestore()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        Guid deviceId = await h.Vault.GetOrCreateDeviceIdAsync().ConfigureAwait(true);
        Assert.Equal(deviceId, Assert.Single(h.Transport.SignInDeviceIds));

        h.Transport.IsConnectedValue = false;
        h.Time.Advance(s_monitor);
        await Spin.UntilAsync(() => h.Time.TimersCreated >= 2, "reconnect delay").ConfigureAwait(true);
        h.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 1, "restore authenticate").ConfigureAwait(true);

        Assert.Equal(deviceId, Assert.Single(h.Transport.AuthDeviceIds));
    }

    [Fact]
    public async Task SignIn_Rejected_StoresNothing()
    {
        using SessionLifecycleHarness h = new();
        h.Transport.EnqueueSignIn(TestData.Reply(string.Empty, OpStatus.Unauthorized, IdentityAuthFailure.InvalidCredentials));

        SessionSignInResult result = await h.Lifecycle.SignInAsync("acme", "a@b.c", "pw", "d").ConfigureAwait(true);

        Assert.Equal(SessionSignInStatus.Rejected, result.Status);
        Assert.Equal(IdentityAuthFailure.InvalidCredentials, result.Failure);
        Assert.Equal(0, h.Vault.Writes);
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
        Assert.Equal(0, h.AuthenticatedCount);
    }

    [Fact]
    public async Task SignIn_TransportFailure_ReturnsUnreachable()
    {
        using SessionLifecycleHarness h = new();
        h.Transport.EnqueueConnectFailure();
        Assert.Equal(SessionSignInStatus.Unreachable, (await h.Lifecycle.SignInAsync("acme", "a@b.c", "pw", "d").ConfigureAwait(true)).Status);

        h.Transport.EnqueueSignInFailure();
        Assert.Equal(SessionSignInStatus.Unreachable, (await h.Lifecycle.SignInAsync("acme", "a@b.c", "pw", "d").ConfigureAwait(true)).Status);

        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);
        Assert.Equal(SessionSignInStatus.Unreachable, (await h.Lifecycle.SignInAsync("acme", "a@b.c", "pw", "d").ConfigureAwait(true)).Status);
        Assert.Equal(0, h.Vault.Writes);
    }

    [Fact]
    public async Task SignIn_VersionMismatch_ReturnsUpdateRequired()
    {
        using SessionLifecycleHarness h = new();
        h.Transport.EnqueueConnect(TransportConnectStatus.VersionMismatch);

        SessionSignInResult result = await h.Lifecycle.SignInAsync("acme", "a@b.c", "pw", "d").ConfigureAwait(true);

        Assert.Equal(SessionSignInStatus.UpdateRequired, result.Status);
        Assert.Equal(0, h.Transport.SignInCalls);
    }

    [Theory]
    [InlineData(OpStatus.RateLimited)]
    [InlineData(OpStatus.Unavailable)]
    [InlineData(OpStatus.Fault)]
    public async Task SignIn_TransientStatus_ReturnsServerBusy(OpStatus status)
    {
        using SessionLifecycleHarness h = new();
        h.Transport.EnqueueSignIn(TestData.Reply(string.Empty, status));

        SessionSignInResult result = await h.Lifecycle.SignInAsync("acme", "a@b.c", "pw", "d").ConfigureAwait(true);

        Assert.Equal(SessionSignInStatus.ServerBusy, result.Status);
        Assert.Equal(0, h.Vault.Writes);
    }

    [Fact]
    public async Task Resume_Restored_WritesRotatedTokenAndRaisesAuthenticated()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("old").ConfigureAwait(true);
        h.Transport.EnqueueAuth(TestData.Reply("new"));
        Action release = h.Transport.HoldAuth();

        h.Lifecycle.Resume(TestData.Entry("old"));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 1, "auth held").ConfigureAwait(true);
        Assert.Equal(SessionState.Reconnecting, h.Lifecycle.State);
        Assert.Equal([SessionState.Reconnecting], [.. h.States]);

        release();
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "authenticated").ConfigureAwait(true);

        Assert.Equal("old", Assert.Single(h.Transport.AuthTokens));
        Assert.Equal("new", (await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))!.Token);
        Assert.Equal(1, h.Vault.Writes);
        Assert.Equal(SessionState.Connected, h.Lifecycle.State);
        Assert.Equal([SessionState.Reconnecting, SessionState.Connected], [.. h.States]);
    }

    [Fact]
    public async Task Resume_PublishesReconnectingBeforeAnyAttemptCanComplete()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("old").ConfigureAwait(true);
        h.Transport.EnqueueAuth(TestData.Reply("new"));
        SessionState[]? snapshot = null;
        h.Lifecycle.Authenticated += _ => Volatile.Write(ref snapshot, [.. h.States]);

        // The race cannot be forced without a scheduler seam; Resume publishing before StartLoop (D4) is the fix.
        h.Lifecycle.Resume(TestData.Entry("old"));
        await Spin.UntilAsync(() => Volatile.Read(ref snapshot) is not null, "authenticated snapshot").ConfigureAwait(true);

        Assert.Equal([SessionState.Reconnecting, SessionState.Connected], snapshot);
    }

    [Fact]
    public async Task Resume_RereadsVaultBeforeEveryAttempt()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("tok-a").ConfigureAwait(true);
        h.Transport.EnqueueAuthFailure();

        h.Lifecycle.Resume(TestData.Entry("tok-a"));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 1 && h.Time.TimersCreated >= 1, "first attempt").ConfigureAwait(true);

        await h.Vault.WriteAsync(TestData.Entry("tok-b")).ConfigureAwait(true);
        h.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "second attempt").ConfigureAwait(true);

        Assert.Equal(["tok-a", "tok-b"], [.. h.Transport.AuthTokens]);
    }

    [Fact]
    public async Task Resume_OverlapReplyWithEmptyToken_KeepsStoredTokenAndDoesNotWrite()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty));

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "authenticated").ConfigureAwait(true);

        Assert.Equal(0, h.Vault.Writes);
        Assert.Equal("stored", (await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))!.Token);
        Assert.Equal(SessionState.Connected, h.Lifecycle.State);
    }

    [Fact]
    public async Task Resume_VaultWriteFails_KeepsRotatedTokenInMemoryAndPersistsItLater()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("old").ConfigureAwait(true);
        h.Vault.FailWrites = true;
        h.Transport.EnqueueAuth(TestData.Reply("rotated-1"));
        h.Transport.EnqueueAuth(TestData.Reply("rotated-2"));

        h.Lifecycle.Resume(TestData.Entry("old"));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1 && h.Time.TimersCreated >= 1, "restored").ConfigureAwait(true);

        // Still signed in, previous entry untouched on disk.
        Assert.Equal(SessionState.Connected, h.Lifecycle.State);
        Assert.Equal(0, h.EndedCount);
        Assert.Equal("old", (await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))!.Token);

        // The disk recovers; the next monitor tick persists the in-memory token.
        h.Vault.FailWrites = false;
        h.Time.Advance(s_monitor);
        await Spin.UntilAsync(() => h.Vault.Writes == 1, "token persisted").ConfigureAwait(true);
        Assert.Equal("rotated-1", (await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))!.Token);

        // A reconnect after a failed write presents the rotated token, never the retired one.
        h.Vault.FailWrites = true;
        h.Transport.IsConnectedValue = false;
        await Spin.UntilAsync(() => h.Time.TimersCreated >= 2, "next monitor timer").ConfigureAwait(true);
        h.Time.Advance(s_monitor);
        await Spin.UntilAsync(() => h.Time.TimersCreated >= 3, "reconnect delay").ConfigureAwait(true);
        h.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 2, "reconnected").ConfigureAwait(true);
        Assert.Equal(["old", "rotated-1"], [.. h.Transport.AuthTokens]);
    }

    [Fact]
    public async Task Resume_PendingTokenIsUsedInsteadOfTheStaleVaultEntry()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("old").ConfigureAwait(true);
        h.Vault.FailWrites = true;
        h.Transport.EnqueueAuth(TestData.Reply("rotated-1"));

        h.Lifecycle.Resume(TestData.Entry("old"));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1 && h.Time.TimersCreated >= 1, "restored").ConfigureAwait(true);
        h.Transport.IsConnectedValue = false;
        h.Time.Advance(s_monitor);
        await Spin.UntilAsync(() => h.Time.TimersCreated >= 2, "reconnect delay").ConfigureAwait(true);
        h.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 2, "reconnected").ConfigureAwait(true);

        Assert.Equal(["old", "rotated-1"], [.. h.Transport.AuthTokens]);
        Assert.Equal(0, h.Vault.Deletes);
    }

    [Fact]
    public async Task Resume_TransportFailure_KeepsTokenAndRetries()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnectFailure();
        h.Transport.EnqueueAuthFailure();

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 1 && h.Time.TimersCreated >= 1, "first attempt").ConfigureAwait(true);
        h.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 1 && h.Time.TimersCreated >= 2, "second attempt").ConfigureAwait(true);
        h.Time.Advance(ReconnectBackoff.DelayFor(1, 0.5));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "third attempt").ConfigureAwait(true);

        Assert.Equal(0, h.Vault.Deletes);
        Assert.NotNull(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
    }

    [Fact]
    public async Task Resume_TransientStatus_KeepsToken()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty, OpStatus.RateLimited));

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.AuthCalls == 1 && h.Time.TimersCreated >= 1, "attempt").ConfigureAwait(true);

        Assert.Equal(0, h.Vault.Deletes);
        Assert.Equal(0, h.Vault.Writes);
        Assert.Equal(SessionState.Reconnecting, h.Lifecycle.State);
        Assert.Equal(0, h.EndedCount);
        Assert.NotNull(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
    }

    [Fact]
    public async Task Resume_ServerRejects_DeletesOnlyThatEntryAndRaisesEndedRejected()
    {
        using SessionLifecycleHarness h = new();
        string otherServer = new('b', 64);
        await h.SeedAsync("stored").ConfigureAwait(true);
        await h.Vault.WriteAsync(TestData.Entry("other", otherServer)).ConfigureAwait(true);
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty, OpStatus.Unauthorized, IdentityAuthFailure.SessionExpired));

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.EndedCount == 1, "ended").ConfigureAwait(true);

        Assert.Equal([SessionEndReason.Rejected], [.. h.EndedReasons]);
        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        Assert.NotNull(await h.Vault.ReadAsync(TestData.Key(otherServer)).ConfigureAwait(true));
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
        Assert.Equal(1, h.Vault.Deletes);

        int connects = h.Transport.ConnectCalls;
        h.Time.Advance(TimeSpan.FromSeconds(60));
        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(1, h.EndedCount);
        Assert.Equal(connects, h.Transport.ConnectCalls);
    }

    [Fact]
    public async Task Resume_EntryMissing_RaisesEndedRejected()
    {
        using SessionLifecycleHarness h = new();

        h.Lifecycle.Resume(TestData.Entry("gone"));
        await Spin.UntilAsync(() => h.EndedCount == 1, "ended").ConfigureAwait(true);

        Assert.Equal([SessionEndReason.Rejected], [.. h.EndedReasons]);
        Assert.Equal(0, h.Transport.ConnectCalls);
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
    }

    [Fact]
    public async Task Reconnect_BackoffSchedule_FollowsCeilings_4_8_16_32_60_60()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        for (int i = 0; i < 8; i++)
        {
            h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);
        }

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 1 && h.Time.TimersCreated == 1, "attempt 1").ConfigureAwait(true);

        int[] ceilings = [4, 8, 16, 32, 60, 60, 60];
        for (int step = 0; step < ceilings.Length; step++)
        {
            Assert.Equal(TimeSpan.FromSeconds(ceilings[step]), ReconnectBackoff.CeilingFor(step));
            TimeSpan delay = ReconnectBackoff.DelayFor(step, 0.5);
            Assert.Equal(TimeSpan.FromSeconds(1 + ((ceilings[step] - 1) * 0.5)), delay);

            h.Time.Advance(delay - TimeSpan.FromMilliseconds(1));
            await Spin.YieldManyAsync().ConfigureAwait(true);
            Assert.Equal(step + 1, h.Transport.ConnectCalls);

            h.Time.Advance(TimeSpan.FromMilliseconds(1));
            int expected = step + 2;
            await Spin.UntilAsync(() => h.Transport.ConnectCalls == expected && h.Time.TimersCreated == expected, "attempt " + expected).ConfigureAwait(true);
        }

        Assert.Equal(0, h.Vault.Deletes);
        Assert.Equal(SessionState.Reconnecting, h.Lifecycle.State);
    }

    [Fact]
    public async Task Reconnect_ConnectionDrop_GoesReconnectingThenConnected_AndRaisesAuthenticatedAgain()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);

        h.Transport.IsConnectedValue = false;
        h.Time.Advance(s_monitor);
        await Spin.UntilAsync(() => h.Time.TimersCreated >= 2, "reconnect delay").ConfigureAwait(true);
        h.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 2, "authenticated again").ConfigureAwait(true);

        Assert.Equal([SessionState.Connected, SessionState.Reconnecting, SessionState.Connected], [.. h.States]);
        Assert.Equal("tok-1", Assert.Single(h.Transport.AuthTokens));
        Assert.Equal("tok-rotated", (await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))!.Token);
        Assert.Equal(0, h.EndedCount);
    }

    [Fact]
    public async Task Reconnect_Success_DoesNotResetBackoff_UntilTheSessionStayedUpForStableUptime()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);

        h.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 1 && h.Time.TimersCreated == 1, "attempt 1").ConfigureAwait(true);
        h.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 2 && h.Time.TimersCreated == 2, "attempt 2").ConfigureAwait(true);
        h.Time.Advance(ReconnectBackoff.DelayFor(1, 0.5));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1 && h.Time.TimersCreated == 3, "restored").ConfigureAwait(true);

        // Drop again right away and fail once: the counter was not reset, so the wait after the drop is step 2.
        h.Transport.EnqueueConnect(TransportConnectStatus.Unreachable);
        h.Transport.IsConnectedValue = false;
        h.Time.Advance(s_monitor);
        await Spin.UntilAsync(() => h.Time.TimersCreated == 4, "delay after drop").ConfigureAwait(true);
        TimeSpan escalated = ReconnectBackoff.DelayFor(2, 0.5);
        h.Time.Advance(escalated - TimeSpan.FromMilliseconds(1));
        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(3, h.Transport.ConnectCalls);
        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        await Spin.UntilAsync(() => h.Transport.ConnectCalls == 4 && h.Time.TimersCreated == 5, "failed attempt after drop").ConfigureAwait(true);

        h.Time.Advance(ReconnectBackoff.DelayFor(3, 0.5));
        await Spin.UntilAsync(() => h.AuthenticatedCount == 2, "restored again").ConfigureAwait(true);
        Assert.Equal(5, h.Transport.ConnectCalls);
    }

    [Fact]
    public async Task OrganizationNameAndLogo_AreStoredAtSignIn_AndOnEveryChange()
    {
        using SessionLifecycleHarness h = new();
        Guid logo = Guid.CreateVersion7();
        h.Transport.EnqueueSignIn(TestData.Reply("tok-1") with { OrganizationName = "Trường A", OrganizationLogoObjectId = logo });
        await h.SignInAsync().ConfigureAwait(true);

        SessionVaultEntry? stored = await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true);
        Assert.Equal(("Trường A", logo), (stored?.OrganizationName, stored!.OrganizationLogoObjectId));

        await h.Lifecycle.UpdateOrganizationAsync("Trường B", Guid.Empty).ConfigureAwait(true);

        stored = await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true);
        Assert.Equal(("Trường B", Guid.Empty), (stored?.OrganizationName, stored!.OrganizationLogoObjectId));
        Assert.Equal("Trường B", h.Lifecycle.Principal!.OrganizationName);
    }

    [Fact]
    public async Task OrganizationName_OfAResume_ReplacesTheStoredOne()
    {
        using SessionLifecycleHarness h = new();
        h.Transport.EnqueueAuth(TestData.Reply("tok-2") with { OrganizationName = "Tên mới" });

        SessionVaultEntry entry = TestData.Entry("stored") with { OrganizationName = "Tên cũ" };
        await h.Vault.WriteAsync(entry).ConfigureAwait(true);

        h.Lifecycle.Resume(entry);
        await Spin.UntilAsync(() => h.AuthenticatedCount == 1 && h.Time.TimersCreated >= 1, "restored").ConfigureAwait(true);

        SessionVaultEntry? stored = await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true);
        Assert.Equal("Tên mới", stored?.OrganizationName);
    }

    [Fact]
    public async Task Revoked_DeletesTokenRaisesEndedRevokedAndSendsNoSignOut()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);

        h.Transport.RaiseRevoked();
        await Spin.UntilAsync(() => h.EndedCount == 1, "ended").ConfigureAwait(true);

        Assert.Equal([SessionEndReason.Revoked], [.. h.EndedReasons]);
        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        Assert.Equal(0, h.Transport.SignOutCalls);
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
        Assert.Null(h.Lifecycle.Principal);
    }

    [Fact]
    public async Task Ended_IsRaisedOnlyOnce_WhenRevokedAndRejectedRace()
    {
        using SessionLifecycleHarness h = new();
        await h.SeedAsync("stored").ConfigureAwait(true);
        h.Transport.EnqueueAuth(TestData.Reply(string.Empty, OpStatus.Unauthorized, IdentityAuthFailure.SessionRevoked));

        h.Lifecycle.Resume(TestData.Entry("stored"));
        h.Transport.RaiseRevoked();
        await Spin.UntilAsync(() => h.EndedCount >= 1 && h.Lifecycle.State == SessionState.SignedOut, "ended").ConfigureAwait(true);
        await Spin.YieldManyAsync(500).ConfigureAwait(true);

        Assert.Equal(1, h.EndedCount);
    }

    [Fact]
    public async Task SignOut_DeletesTokenThenSendsSignOut_AndDoesNotRaiseEnded()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);

        await h.Lifecycle.SignOutAsync().ConfigureAwait(true);

        Assert.Equal(["delete", "signout"], [.. h.Transport.Log]);
        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        Assert.Equal(0, h.EndedCount);
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
        Assert.Equal(SessionState.SignedOut, h.States.Last());
    }

    [Fact]
    public async Task SignOut_Offline_DeletesTokenWithoutCallingTransport()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        h.Transport.IsConnectedValue = false;

        await h.Lifecycle.SignOutAsync().ConfigureAwait(true);

        Assert.Equal(0, h.Transport.SignOutCalls);
        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
    }

    [Fact]
    public async Task SignOut_TransportThrows_StillDeletesToken()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        h.Transport.SignOutThrows = true;

        await h.Lifecycle.SignOutAsync().ConfigureAwait(true);

        Assert.Equal(1, h.Transport.SignOutCalls);
        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
    }

    [Fact]
    public async Task SignOut_CompletesWhenRevokedPushArrivesBeforeTheReply()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        h.Transport.HangSignOut = true;

        Task signOut = h.Lifecycle.SignOutAsync();
        await Spin.UntilAsync(() => h.Transport.SignOutCalls == 1, "sign-out sent").ConfigureAwait(true);
        Assert.False(signOut.IsCompleted);

        h.Transport.RaiseRevoked(SessionRevokeReason.UserSignOut);
        await signOut.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Null(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        Assert.Equal(0, h.EndedCount);
        Assert.Equal(SessionState.SignedOut, h.Lifecycle.State);
    }

    [Fact]
    public async Task Dispose_StopsLoop_AndKeepsToken()
    {
        using SessionLifecycleHarness h = new();
        await h.SignInAsync().ConfigureAwait(true);
        h.Vault.ResetCounters();

        await h.Lifecycle.DisposeAsync().ConfigureAwait(true);
        h.Transport.IsConnectedValue = false;
        h.Time.Advance(TimeSpan.FromSeconds(60));
        await Spin.YieldManyAsync().ConfigureAwait(true);

        Assert.Equal(0, h.Transport.AuthCalls);
        Assert.Equal(0, h.Transport.SignOutCalls);
        Assert.Equal(0, h.Vault.Deletes);
        Assert.NotNull(await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true));
        h.Transport.RaiseRevoked();
        await Spin.YieldManyAsync().ConfigureAwait(true);
        Assert.Equal(0, h.EndedCount);
    }
}
