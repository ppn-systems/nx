// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Session;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;
using NSubstitute;
using Xunit;

namespace Nx.Web.Tests;

public sealed class AdminSessionReconnectTests : IAsyncLifetime
{
    private static readonly Guid s_organization = Guid.CreateVersion7();
    private static readonly Guid s_member = Guid.CreateVersion7();
    private static readonly Guid s_deviceSession = Guid.CreateVersion7();

    private readonly List<AdminSession> _created = [];
    private readonly InMemoryVault _vault = new();
    private readonly RecordingLock _lock = new();
    private readonly SessionFactoryFake _factory = new();
    private readonly FakeTimeProvider _time = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task Reconnect_Unreachable_BacksOff_1s_2s_5s_Then_10s()
    {
        this._vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        for (int i = 0; i < 12; i++)
        {
            this._factory.Enqueue(UnreachableSession());
        }

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.True(admin.IsOffline);
        Assert.Equal(1, this._factory.Created);

        // Delay-first schedule: 1 s, 2 s, 5 s, then the steady 10 s.
        int expected = 1;
        foreach (int seconds in new[] { 1, 2, 5, 10, 10 })
        {
            await SettleAsync();
            this._time.Advance(TimeSpan.FromSeconds(seconds) - TimeSpan.FromMilliseconds(1));
            await SettleAsync();
            Assert.Equal(expected, this._factory.Created);

            this._time.Advance(TimeSpan.FromMilliseconds(1));
            expected++;
            Assert.True(SpinWait.SpinUntil(() => this._factory.Created >= expected, TimeSpan.FromSeconds(10)));
            Assert.Equal(expected, this._factory.Created);
        }

        Assert.Equal(0, this._vault.ClearCount);
    }

    [Theory]
    [InlineData(OpStatus.RateLimited)]
    [InlineData(OpStatus.Unavailable)]
    [InlineData(OpStatus.Fault)]
    public async Task Restore_TransientStatus_KeepsVaultAndStaysOffline(OpStatus transient)
    {
        this._vault.Local = new VaultEntry("nxs_keep", "acme", s_member.ToString(), "Owner");
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(transient, IdentityAuthFailure.None, string.Empty, Guid.Empty, Guid.Empty, Guid.Empty, string.Empty)));
        this._factory.Enqueue(session);

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.Equal(0, this._vault.ClearCount);
        Assert.Equal("nxs_keep", this._vault.Local!.Token);
        Assert.True(admin.IsOffline);
        Assert.NotEqual(AdminState.SignedOut, admin.State);
    }

    [Fact]
    public async Task Reconnect_ServerRejectsToken_SignsOutAndClearsVault()
    {
        this._vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession first = SessionFactoryFake.NewSession();
        _ = first.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AuthOk("nxs_rotated")));
        this._factory.Enqueue(first);
        AdminSession admin = this.Create();
        await admin.StartAsync();
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.Equal(0, this._vault.ClearCount);

        _ = first.IsNegotiated.Returns(false);
        ISocketSession second = SessionFactoryFake.NewSession();
        _ = second.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(OpStatus.Unauthorized, IdentityAuthFailure.SessionRevoked, string.Empty, Guid.Empty, Guid.Empty, Guid.Empty, string.Empty)));
        this._factory.Enqueue(second);

        this._time.Advance(TimeSpan.FromSeconds(3));

        Assert.True(SpinWait.SpinUntil(() => admin.State == AdminState.SignedOut, TimeSpan.FromSeconds(10)));
        Assert.Equal(1, this._vault.ClearCount);
        Assert.Null(this._vault.Local);
    }

    [Fact]
    public async Task Restore_ThenAcknowledgeNotice_DoesNotRewriteVault()
    {
        this._vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AuthOk("nxs_rotated")));
        _ = session.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(2, 1, DateTimeOffset.UnixEpoch)));
        this._factory.Enqueue(session);
        AdminSession admin = this.Create();
        await admin.StartAsync();
        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        int writesAfterRestore = this._vault.WriteCount;
        Assert.Equal(1, writesAfterRestore);

        OpStatus status = await admin.AcknowledgePrivacyNoticeAsync();

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.Equal(writesAfterRestore, this._vault.WriteCount);
        Assert.Equal("nxs_rotated", this._vault.Local!.Token);
    }

    [Fact]
    public async Task ChangePassword_NoticeStatusUnreadable_RevokesAndSignsOut()
    {
        ISocketSession session = this.QueueSignIn(mustChange: true);
        _ = session.ChangeOwnPasswordAsync("temp", "new-pass", false, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        _ = session.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(null));
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = await admin.SignInAsync("acme", "o@acme.vn", "temp", remember: true);
        Assert.Equal(AdminState.MustChangePassword, admin.State);

        OpStatus status = await admin.ChangePasswordAsync("temp", "new-pass");

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Null(this._vault.Local);
        _ = session.Received(1).RevokeDeviceSessionAsync(s_member, s_deviceSession, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Vault_NeverContainsPasswordOrPermissions()
    {
        const string Password = "Sup3r-Secret-pw";
        _ = this.QueueSignIn(mustChange: false);
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", Password, remember: true);

        Assert.True(result.IsOk);
        VaultEntry stored = Assert.IsType<VaultEntry>(this._vault.Local);
        string joined = string.Join('|', stored.Token, stored.OrganizationSlug, stored.MemberId, stored.DisplayName);
        Assert.DoesNotContain(Password, joined, StringComparison.Ordinal);
        Assert.DoesNotContain("*", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("owner", joined, StringComparison.Ordinal);
        Assert.Equal("nxs_signin", stored.Token);
        Assert.Equal("acme", stored.OrganizationSlug);
        Assert.Equal(s_member.ToString(), stored.MemberId);
        Assert.Equal("Owner", stored.DisplayName);
        Assert.True(stored.Persistent);
    }

    private static async Task SettleAsync() => await Task.Delay(75).ConfigureAwait(false);

    private static ISocketSession UnreachableSession()
    {
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new WireHelloOutcome(WireHelloStatus.AlreadyNegotiated, 0)));
        return session;
    }

    private static SessionAuthOutcome AuthOk(string rotated)
        => new(OpStatus.Ok, IdentityAuthFailure.None, rotated, s_organization, s_member, s_deviceSession, "Owner", ["owner"], ["*"]);

    private AdminSession Create()
    {
        AdminSession admin = new(
            new ServerOptions { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" },
            "admin.example.com",
            this._factory,
            this._vault,
            this._lock,
            this._time);
        this._created.Add(admin);
        return admin;
    }

    private ISocketSession QueueSignIn(bool mustChange)
    {
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SignInWithPasswordOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "nxs_signin",
                s_organization,
                s_member,
                s_deviceSession,
                "Owner",
                ["owner"],
                ["*"],
                mustChange,
                string.Empty)));
        _ = session.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        this._factory.Enqueue(session);
        return session;
    }
}
