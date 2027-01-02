// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Session;
using Nx.Contracts.Common;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Nx.Web.Tests.Session;

public sealed class AdminSessionTests : AdminSessionFixture
{
    private readonly FakeTimeProvider _time = new();

    [Fact]
    public async Task SignIn_Remember_StoresVaultInLocalStore()
    {
        ISocketSession session = this.QueueSignIn(mustChange: false);
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        Assert.True(result.IsOk);
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.NotNull(this.Vault.Local);
        Assert.Null(this.Vault.SessionStore);
        Assert.Equal("nxs_signin", this.Vault.Local!.Token);
        Assert.Equal("acme", this.Vault.Local.OrganizationSlug);
        Assert.DoesNotContain("secret", this.Vault.Local.ToString(), StringComparison.Ordinal);
        _ = session.DeviceSessions.Received(1).SignInWithPasswordAsync("acme", "o@acme.vn", "secret", Arg.Any<Guid>(), "Web admin", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LoginScreen_Submit_TrimsSlugAndEmailBeforeSending_SoWhitespaceCannotExceedExactBounds()
    {
        ISocketSession session = this.QueueSignIn(mustChange: false);
        AdminSession admin = this.Create();
        await admin.StartAsync();

        LoginScreen screen = new(admin)
        {
            OrganizationSlug = "  acme  ",
            Email = "\t o@acme.vn ",
            Password = " secret ",
        };

        bool ok = await screen.SubmitAsync();

        Assert.True(ok);
        _ = session.DeviceSessions.Received(1).SignInWithPasswordAsync("acme", "o@acme.vn", " secret ", Arg.Any<Guid>(), "Web admin", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SignIn_NoRemember_StoresVaultInSessionStoreOnly()
    {
        _ = this.QueueSignIn(mustChange: false);
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: false);

        Assert.True(result.IsOk);
        Assert.Null(this.Vault.Local);
        Assert.NotNull(this.Vault.SessionStore);
        Assert.Equal("nxs_signin", this.Vault.SessionStore!.Token);
    }

    [Fact]
    public async Task Restore_RunsInsideCrossTabLockAndRereadsVault()
    {
        this.Vault.Local = new VaultEntry("nxs_stale", "acme", s_member.ToString(), "Owner");
        bool heldDuringAuth = false;
        string? tokenUsed = null;
        ISocketSession session = this.QueueRestore();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                heldDuringAuth = this.Lock.IsHeld;
                tokenUsed = call.ArgAt<string>(0);
                return Task.FromResult(AuthOk("nxs_rotated"));
            });

        // Another tab rotates the token while this tab waits for the lock.
        this.Lock.OnEnter = () => this.Vault.Local = new VaultEntry("nxs_fresh", "acme", s_member.ToString(), "Owner");

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.True(heldDuringAuth);
        Assert.Equal("nxs_fresh", tokenUsed);
        Assert.Equal(1, this.Lock.Entered);
        Assert.Equal(AdminState.SignedIn, admin.State);
    }

    [Fact]
    public async Task Restore_CustomRoleAdmin_KeepsAdminAccess()
    {
        // Member's only admin permission comes from a custom role; the system role (Member) grants none.
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AuthOk("nxs_rotated", AdminPermissions.RoleRead)));
        this.Factory.Enqueue(session);

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.True(admin.Permissions.Has(AdminPermissions.RoleRead));
        Assert.False(admin.Permissions.Has(AdminPermissions.MemberCreate));
        Assert.NotNull(this.Vault.Local);
    }

    [Fact]
    public async Task Restore_OverlapReplyWithEmptyToken_KeepsStoredToken()
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AuthOk(string.Empty)));
        this.Factory.Enqueue(session);

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.NotNull(this.Vault.Local);
        Assert.Equal("nxs_stored", this.Vault.Local!.Token);
    }

    [Fact]
    public async Task Restore_NetworkFailure_KeepsVault()
    {
        this.Vault.Local = new VaultEntry("nxs_keep", "acme", s_member.ToString(), "Owner");
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<Task<SessionAuthOutcome>>(_ => throw new TimeoutException());
        this.Factory.Enqueue(session);

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.Equal("nxs_keep", this.Vault.Local!.Token);
        Assert.Equal(0, this.Vault.ClearCount);
        Assert.Equal(AdminState.Starting, admin.State);
        Assert.True(admin.IsOffline);
    }

    [Theory]
    [InlineData(true, IdentityAuthFailure.SessionRevoked)]
    [InlineData(false, IdentityAuthFailure.SessionExpired)] // Signed in without "remember me".
    public async Task Restore_ServerRejects_ClearsVault(bool remembered, IdentityAuthFailure failure)
    {
        VaultEntry dead = new("nxs_dead", "acme", s_member.ToString(), "Owner", remembered);
        if (remembered)
        {
            this.Vault.Local = dead;
        }
        else
        {
            this.Vault.SessionStore = dead;
        }

        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AuthFail(failure)));
        this.Factory.Enqueue(session);

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.Null(this.Vault.Local);
        Assert.Null(this.Vault.SessionStore);
        Assert.Equal(AdminState.SignedOut, admin.State);
    }

    [Fact]
    public async Task Restore_RotatedToken_ReplacesStoredToken()
    {
        this.Vault.Local = new VaultEntry("nxs_before", "acme", s_member.ToString(), "Owner");
        _ = this.QueueRestore();

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.Equal("nxs_rotated", this.Vault.Local!.Token);
        Assert.Equal("Owner", admin.DisplayName);
        Assert.True(admin.Can("organization.member.read"));
    }

    [Fact]
    public async Task VaultRemovedByOtherTab_SignsOutWithoutServerCall()
    {
        this.Vault.Local = new VaultEntry("nxs_a", "acme", s_member.ToString(), "Owner");
        ISocketSession session = this.QueueRestore();
        AdminSession admin = this.Create();
        await admin.StartAsync();
        Assert.Equal(AdminState.SignedIn, admin.State);

        this.Vault.SimulateRemovedByOtherTab();

        Assert.Equal(AdminState.SignedOut, admin.State);
        _ = session.DeviceSessions.DidNotReceive().RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SignIn_WithoutAdminPermission_RevokesAndClears()
    {
        ISocketSession session = this.QueueSignIn(mustChange: false, "chat.message.post");
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "m@acme.vn", "pw", remember: true);

        Assert.Equal(SignInProblem.NoAdminAccess, result.Problem);
        Assert.True(admin.NoAdminAccess);
        Assert.Null(this.Vault.Local);
        Assert.Equal(AdminState.SignedOut, admin.State);
        _ = session.DeviceSessions.Received(1).RevokeDeviceSessionAsync(s_member, s_deviceSession, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SignIn_MustChangePassword_BlocksUntilChanged()
    {
        ISocketSession session = this.QueueSignIn(mustChange: true);
        _ = session.DeviceSessions.ChangeOwnPasswordAsync("temp", "new-pass", false, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new PasswordWriteSnapshot(OpStatus.Ok)));
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", "temp", remember: true);

        Assert.True(result.IsOk);
        Assert.Equal(AdminState.MustChangePassword, admin.State);
        Assert.Null(this.Vault.Local);

        (OpStatus status, _) = await admin.ChangePasswordAsync("temp", "new-pass");

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.Equal("nxs_signin", this.Vault.Local!.Token);
    }

    [Fact]
    public async Task MustChangePassword_ListsNoChannelAccount_UntilThePasswordIsChanged()
    {
        ISocketSession session = this.QueueSignIn(mustChange: true);
        _ = session.DeviceSessions.ChangeOwnPasswordAsync("temp", "new-pass", false, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new PasswordWriteSnapshot(OpStatus.Ok)));
        _ = session.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Ok, [], false)));
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = await admin.SignInAsync("acme", "o@acme.vn", "temp", remember: true);
        using ChannelAccountsScreen screen = new(() => admin.ChannelAccounts, admin.Can, this._time);

        await screen.SyncAsync();
        _ = session.ChannelAccounts.DidNotReceive().ListChannelAccountsAsync(Arg.Any<CancellationToken>());

        _ = await admin.ChangePasswordAsync("temp", "new-pass");
        await screen.SyncAsync();

        _ = session.ChannelAccounts.Received(1).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangePasswordScreen_NamesTheTemporaryPasswordAsTheNewOne_AndSendsNothing()
    {
        ISocketSession session = this.QueueSignIn(mustChange: true);
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = await admin.SignInAsync("acme", "o@acme.vn", "temp", remember: true);
        ChangePasswordScreen screen = new(admin) { CurrentPassword = "temp", NewPassword = "temp", Confirm = "temp" };

        Assert.False(await screen.SubmitAsync());

        Assert.Equal("ChangePassword_Error_Same", screen.ErrorKey);
        _ = session.DeviceSessions.DidNotReceiveWithAnyArgs().ChangeOwnPasswordAsync(string.Empty, string.Empty);
    }

    [Fact]
    public async Task OrganizationName_ComesWithTheSession_AndFollowsThePush()
    {
        this.Vault.Local = new VaultEntry("nxs_a", "acme", s_member.ToString(), "Owner");
        Action<string, Guid>? push = null;
        ISocketSession session = this.QueueRestore();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AuthOk("nxs_rotated") with { OrganizationName = "Trường A" }));
        _ = session.Settings.SubscribeOrganizationProfileChanged(Arg.Do<Action<string, Guid>>(cb => push = cb)).Returns(Substitute.For<IDisposable>());
        AdminSession admin = this.Create();
        await admin.StartAsync();
        Assert.Equal("Trường A", admin.OrganizationName);
        int changes = 0;
        admin.Changed += () => changes++;

        push!("Trường B", Guid.Empty);

        Assert.Equal("Trường B", admin.OrganizationName);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task OrganizationLogo_ComesWithTheSession_FollowsAPushWithTheSameName_AndGoesAtSignOut()
    {
        this.Vault.Local = new VaultEntry("nxs_a", "acme", s_member.ToString(), "Owner");
        Guid first = Guid.CreateVersion7();
        Guid second = Guid.CreateVersion7();
        Action<string, Guid>? push = null;
        ISocketSession session = this.QueueRestore();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AuthOk("nxs_rotated") with { OrganizationName = "Trường A", OrganizationLogoObjectId = first }));
        _ = session.Settings.SubscribeOrganizationProfileChanged(Arg.Do<Action<string, Guid>>(cb => push = cb)).Returns(Substitute.For<IDisposable>());
        AdminSession admin = this.Create();
        await admin.StartAsync();
        Assert.Equal(first, admin.OrganizationLogoId);
        int changes = 0;
        admin.Changed += () => changes++;

        push!("Trường A", second);

        Assert.Equal(second, admin.OrganizationLogoId);
        Assert.Equal(1, changes);
        await admin.SignOutAsync();
        Assert.Equal(Guid.Empty, admin.OrganizationLogoId);
    }

    [Fact]
    public async Task SessionRevokedPush_ClearsStore()
    {
        this.Vault.Local = new VaultEntry("nxs_a", "acme", s_member.ToString(), "Owner");
        Action<SessionRevokeReason>? push = null;
        ISocketSession session = this.QueueRestore();
        _ = session.DeviceSessions.SubscribeSessionRevoked(Arg.Do<Action<SessionRevokeReason>>(cb => push = cb)).Returns(Substitute.For<IDisposable>());
        AdminSession admin = this.Create();
        await admin.StartAsync();
        Assert.NotNull(push);

        push!(SessionRevokeReason.AdminRevoked);

        Assert.Null(this.Vault.Local);
        Assert.Equal(AdminState.SignedOut, admin.State);
    }

    [Fact]
    public async Task UnavailableConfiguration_StaysOfflineAndNeverConnects()
    {
        this.Vault.Local = new VaultEntry("nxs_keep", "acme", s_member.ToString(), "Owner");
        ServerOptions unavailable = new() { IsUnavailable = true };
        AdminSession admin = this.Create(unavailable);

        await admin.StartAsync();

        Assert.Equal(AdminState.Starting, admin.State);
        Assert.True(admin.IsOffline);
        Assert.Equal(0, this.Factory.Created);
        Assert.Equal("nxs_keep", this.Vault.Local!.Token);
    }

    [Fact]
    public async Task InvalidConfiguration_NeverConnects()
    {
        ServerOptions malformed = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = "zz" };
        AdminSession admin = this.Create(malformed);

        await admin.StartAsync();

        Assert.Equal(AdminState.ConfigurationError, admin.State);
        Assert.Equal(0, this.Factory.Created);
    }

    [Fact]
    public async Task MissingKey_StartsInServerTrustRequired_AndOpensNoSocket()
    {
        this.Vault.Local = new VaultEntry("nxs_keep", "acme", s_member.ToString(), "Owner");
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = string.Empty };
        IServerKeyProbe probe = Substitute.For<IServerKeyProbe>();
        _ = probe.ProbeAsync(Arg.Any<Uri>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerKeyProbeResult(ServerProbeStatus.TofuConfirmationRequired, new string('b', 64))));
        AdminSession admin = this.Create(options, new ServerTrust(options, ServerSelectionFixture.Create(options), new InMemoryServerKeyStore(), probe, new FakeTimeProvider()));

        await admin.StartAsync();

        Assert.Equal(AdminState.ServerTrustRequired, admin.State);
        Assert.Equal(ServerTrustState.ConfirmationRequired, admin.Trust.State);
        Assert.Equal(0, this.Factory.Created);
        Assert.Equal("nxs_keep", this.Vault.Local!.Token);
    }

    [Fact]
    public async Task Restore_AfterRestore_ConnectionLoopReconnectsWithStoredToken()
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession first = this.QueueRestore();
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = first.IsNegotiated.Returns(false);
        TaskCompletionSource<string> seen = this.QueueReconnect("nxs_rotated2");

        this._time.Advance(TimeSpan.FromSeconds(3));

        Assert.Equal("nxs_rotated", await seen.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(AdminState.SignedIn, admin.State);
    }

    [Fact]
    public async Task Restore_RotatedTokenWriteFails_ReconnectPresentsRotatedTokenNotStaleToken()
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        this.Vault.FailWrites = true;
        ISocketSession first = this.QueueRestore();
        AdminSession admin = this.Create();
        int changed = 0;
        admin.Changed += () => changed++;
        await admin.StartAsync();
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.True(admin.SessionNotSaved);
        Assert.Null(this.Vault.Local);
        Assert.Null(this.Vault.SessionStore);
        Assert.True(this.Vault.ClearCount >= 1);
        Assert.True(changed > 0);
        _ = first.IsNegotiated.Returns(false);
        TaskCompletionSource<string> seen = this.QueueReconnect("nxs_rotated2");

        this._time.Advance(TimeSpan.FromSeconds(3));

        Assert.Equal("nxs_rotated", await seen.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.NotEqual(AdminState.SignedOut, admin.State);
        Assert.True(admin.SessionNotSaved);
    }

    [Fact]
    public async Task Restore_StorageRecovers_WritesAgainAndClearsNotice()
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        this.Vault.FailWrites = true;
        ISocketSession first = this.QueueRestore();
        AdminSession admin = this.Create();
        await admin.StartAsync();
        Assert.True(admin.SessionNotSaved);
        this.Vault.FailWrites = false;
        _ = first.IsNegotiated.Returns(false);
        TaskCompletionSource<string> seen = this.QueueReconnect("nxs_rotated2");

        // The rotated token write clears the notice and raises Changed; await that, never poll.
        TaskCompletionSource notSavedCleared = new(TaskCreationOptions.RunContinuationsAsynchronously);
        admin.Changed += () =>
        {
            if (!admin.SessionNotSaved)
            {
                _ = notSavedCleared.TrySetResult();
            }
        };

        this._time.Advance(TimeSpan.FromSeconds(3));
        _ = await seen.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await notSavedCleared.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(admin.SessionNotSaved);
        Assert.Equal("nxs_rotated2", this.Vault.Local!.Token);
    }

    [Fact]
    public async Task SignOut_AfterFailedWrite_ClearsNotice()
    {
        _ = this.QueueSignIn(mustChange: false);
        AdminSession admin = this.Create();
        await admin.StartAsync();
        this.Vault.FailWrites = true;
        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);
        Assert.True(result.IsOk);
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.True(admin.SessionNotSaved);

        await admin.SignOutAsync();

        Assert.False(admin.SessionNotSaved);
        Assert.Equal(AdminState.SignedOut, admin.State);
    }

    // Signs in with a temporary password on the queued session and fills the form with a new one.
    private async Task<(AdminSession Admin, ChangePasswordScreen Screen)> MustChangeAsync()
    {
        AdminSession admin = this.Create();
        await admin.StartAsync().ConfigureAwait(true);
        _ = await admin.SignInAsync("acme", "o@acme.vn", "temp", remember: true).ConfigureAwait(true);
        return (admin, new ChangePasswordScreen(admin) { CurrentPassword = "temp", NewPassword = "new-pass", Confirm = "new-pass" });
    }

    private AdminSession Create(ServerOptions? options = null, ServerTrust? trust = null) => this.Create(this.Factory, this._time, options, trust);

    // Queues the session the next reconnect uses; the returned source completes with the token it was asked to authenticate.
    private TaskCompletionSource<string> QueueReconnect(string rotated)
    {
        TaskCompletionSource<string> seen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ISocketSession second = FakeSocketSessionFactory.NewSession();
        _ = second.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = seen.TrySetResult(call.ArgAt<string>(0));
                return Task.FromResult(AuthOk(rotated));
            });
        this.Factory.Enqueue(second);
        return seen;
    }

    [Theory]
    [InlineData(ProtocolReason.TOKEN_EXPIRED)]
    [InlineData(ProtocolReason.TOKEN_REVOKED)]
    [InlineData(ProtocolReason.UNAUTHENTICATED)]
    public async Task Restore_RefusedAsUnauthorized_EndsLikeAnExpiredSession(ProtocolReason reason)
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(Refusal(reason));
        this.Factory.Enqueue(session);
        AdminSession admin = this.Create();

        await admin.StartAsync();

        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Null(this.Vault.Local);
        Assert.False(admin.IsOffline);
        Assert.Equal(1, this.Factory.Created);
    }

    [Theory]
    [InlineData(ProtocolReason.RATE_LIMITED)]
    [InlineData(ProtocolReason.SERVICE_UNAVAILABLE)]
    public async Task Restore_RefusedForNow_KeepsTheStoredSession(ProtocolReason reason)
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(Refusal(reason));
        this.Factory.Enqueue(session);
        AdminSession admin = this.Create();

        await admin.StartAsync();

        Assert.NotNull(this.Vault.Local);
        Assert.True(admin.IsOffline);
    }

    [Theory]
    [InlineData(ProtocolReason.RATE_LIMITED, "Error_RateLimited")]
    [InlineData(ProtocolReason.SERVICE_UNAVAILABLE, "Error_Unavailable")]
    [InlineData(ProtocolReason.FORBIDDEN, "Error_Forbidden")]
    public async Task SignIn_Refused_ShowsTheStatusText(ProtocolReason reason, string expected)
    {
        ISocketSession session = this.QueueSignIn(mustChange: false);
        _ = session.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(Refusal(reason));
        AdminSession admin = this.Create();
        await admin.StartAsync();
        LoginScreen screen = new(admin) { Email = "o@acme.vn", Password = "secret" };

        bool ok = await screen.SubmitAsync();

        Assert.False(ok);
        Assert.Equal(expected, screen.ErrorKey);
    }

    [Theory]
    [InlineData(ProtocolReason.RATE_LIMITED, "Error_RateLimited")]
    [InlineData(ProtocolReason.UNAUTHENTICATED, "Error_Unauthorized")]
    public async Task ChangePassword_Refused_ShowsTheStatusText(ProtocolReason reason, string expected)
    {
        ISocketSession session = this.QueueSignIn(mustChange: true);
        _ = session.DeviceSessions.ChangeOwnPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(Refusal(reason));
        (AdminSession admin, ChangePasswordScreen screen) = await this.MustChangeAsync();

        bool ok = await screen.SubmitAsync();

        Assert.False(ok);
        Assert.Equal(expected, screen.ErrorKey);
        Assert.Equal(AdminState.MustChangePassword, admin.State);
    }

    [Fact]
    public async Task ChangePassword_TooShortForTheOrganization_NamesTheNeededLength()
    {
        ISocketSession session = this.QueueSignIn(mustChange: true);
        _ = session.DeviceSessions.ChangeOwnPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new PasswordWriteSnapshot(OpStatus.Invalid, 16));
        (_, ChangePasswordScreen screen) = await this.MustChangeAsync();

        bool ok = await screen.SubmitAsync();

        Assert.False(ok);
        Assert.Equal(("Error_PasswordTooShort", 16), (screen.ErrorKey, screen.MinPasswordLength));
        Assert.Equal(FormField.Password, screen.FieldInError);
    }

    [Fact]
    public async Task ChangePassword_Conflict_SaysItWasNotSavedAndToSignInAgain()
    {
        ISocketSession session = this.QueueSignIn(mustChange: true);
        _ = session.DeviceSessions.ChangeOwnPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new PasswordWriteSnapshot(OpStatus.Conflict));
        (_, ChangePasswordScreen screen) = await this.MustChangeAsync();

        bool ok = await screen.SubmitAsync();

        Assert.False(ok);
        Assert.Equal("ChangePassword_Error_Conflict", screen.ErrorKey);
    }

    [Theory]
    [InlineData(ProtocolReason.UNAUTHENTICATED, true)]
    [InlineData(ProtocolReason.FORBIDDEN, true)]
    [InlineData(ProtocolReason.RATE_LIMITED, false)]
    public async Task Restore_NoticeReadRefused_ClearsTheStoredSessionOnlyWhenRetryingCannotHelp(ProtocolReason reason, bool cleared)
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession session = this.QueueRestore();
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(reason));
        AdminSession admin = this.Create();

        await admin.StartAsync();

        Assert.Equal(cleared, this.Vault.Local is null);
        Assert.Equal(cleared ? AdminState.SignedOut : AdminState.Starting, admin.State);
    }

    [Fact]
    public async Task SignIn_NoticeReadRefused_ShowsTheStatusText()
    {
        ISocketSession session = this.QueueSignIn(mustChange: false);
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(ProtocolReason.RATE_LIMITED));
        AdminSession admin = this.Create();
        await admin.StartAsync();
        LoginScreen screen = new(admin) { Email = "o@acme.vn", Password = "secret" };

        bool ok = await screen.SubmitAsync();

        Assert.False(ok);
        Assert.Equal("Error_RateLimited", screen.ErrorKey);
    }

    [Fact]
    public async Task AcknowledgePrivacyNotice_Refused_ReturnsTheStatusOfTheRefusal()
    {
        ISocketSession session = this.QueueSignIn(mustChange: false);
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(PrivacyNoticeText.CurrentVersion, 0)));
        _ = session.Compliance.AcknowledgePrivacyNoticeAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(Refusal(ProtocolReason.RATE_LIMITED));
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        OpStatus status = await admin.AcknowledgePrivacyNoticeAsync();

        Assert.Equal(OpStatus.RateLimited, status);
        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
    }

    private static RequestRejectedException Refusal(ProtocolReason reason)
        => new(reason, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0);

    private ISocketSession QueueRestore()
    {
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AuthOk("nxs_rotated")));
        this.Factory.Enqueue(session);
        return session;
    }

    private static SessionAuthOutcome AuthFail(IdentityAuthFailure failure)
        => new(OpStatus.Unauthorized, failure, string.Empty, Guid.Empty, Guid.Empty, Guid.Empty, string.Empty);
}
