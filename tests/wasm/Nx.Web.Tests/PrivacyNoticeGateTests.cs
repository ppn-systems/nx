// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;
using NSubstitute;
using Xunit;

namespace Nx.Web.Tests;

public sealed class PrivacyNoticeGateTests : IAsyncLifetime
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
        foreach (AdminSession admin in _created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task SignIn_NoticeNotAcknowledged_StateIsPrivacyNoticeRequired_VaultNotWritten()
    {
        _ = this.QueueSignIn(mustChange: false, acknowledged: 0);
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        Assert.True(result.IsOk);
        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.Equal(PrivacyNoticeText.Version, admin.PrivacyNoticeVersion);
        Assert.Null(this._vault.Local);
        Assert.Null(this._vault.SessionStore);
    }

    [Fact]
    public async Task SignIn_NoticeAcknowledged_GoesStraightToSignedIn()
    {
        _ = this.QueueSignIn(mustChange: false, acknowledged: PrivacyNoticeText.Version);
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        Assert.True(result.IsOk);
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.NotNull(this._vault.Local);
    }

    [Fact]
    public async Task Acknowledge_Ok_StoresTokenAndBecomesSignedIn()
    {
        ISocketSession session = this.QueueSignIn(mustChange: false, acknowledged: 0);
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        OpStatus status = await admin.AcknowledgePrivacyNoticeAsync();

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.Equal("nxs_signin", this._vault.Local!.Token);
        _ = session.Compliance.Received(1).AcknowledgePrivacyNoticeAsync(PrivacyNoticeText.Version, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Acknowledge_Failure_StaysOnNotice()
    {
        ISocketSession session = this.QueueSignIn(mustChange: false, acknowledged: 0);
        _ = session.Compliance.AcknowledgePrivacyNoticeAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Invalid));
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        OpStatus status = await admin.AcknowledgePrivacyNoticeAsync();

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.Null(this._vault.Local);
    }

    [Fact]
    public async Task MustChangePassword_ThenNotice_PasswordComesFirst()
    {
        ISocketSession session = this.QueueSignIn(mustChange: true, acknowledged: 0);
        _ = session.DeviceSessions.ChangeOwnPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new PasswordWriteSnapshot(OpStatus.Ok)));
        AdminSession admin = this.Create();
        await admin.StartAsync();

        _ = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);
        Assert.Equal(AdminState.MustChangePassword, admin.State);
        _ = session.Compliance.DidNotReceive().GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>());

        _ = await admin.ChangePasswordAsync("secret", "new-secret-1");
        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.Null(this._vault.Local);

        _ = await admin.AcknowledgePrivacyNoticeAsync();
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.Equal("nxs_signin", this._vault.Local!.Token);
    }

    [Fact]
    public async Task StatusCallFails_DoesNotEnterSignedIn()
    {
        ISocketSession session = this.QueueSignIn(mustChange: false, acknowledged: 0);
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(null));
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        Assert.False(result.IsOk);
        Assert.NotEqual(AdminState.SignedIn, admin.State);
        Assert.NotEqual(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.Null(this._vault.Local);
    }

    [Fact]
    public async Task StatusCallThrowsTransportFailure_DoesNotEnterSignedIn()
    {
        ISocketSession session = this.QueueSignIn(mustChange: false, acknowledged: 0);
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>()).Returns<Task<PrivacyNoticeStatusSnapshot?>>(_ => throw new HttpRequestException("down"));
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        Assert.False(result.IsOk);
        Assert.NotEqual(AdminState.SignedIn, admin.State);
        Assert.Null(this._vault.Local);
    }

    [Fact]
    public async Task Decline_SignsOutAndClearsVault()
    {
        _ = this.QueueSignIn(mustChange: false, acknowledged: 0);
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);
        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);

        await admin.SignOutAsync();

        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Null(this._vault.Local);
        Assert.Null(this._vault.SessionStore);
    }

    [Fact]
    public async Task VersionBumpOnRestore_ReturnsToNoticeGate()
    {
        this._vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "nxs_rotated",
                s_organization,
                s_member,
                s_deviceSession,
                "Owner",
                ["*"])));
        // The server is at version 2 while this member only acknowledged version 1.
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(PrivacyNoticeText.Version, 1)));
        this._factory.Enqueue(session);

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.Equal(PrivacyNoticeText.Version, admin.PrivacyNoticeVersion);

        OpStatus status = await admin.AcknowledgePrivacyNoticeAsync();
        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(AdminState.SignedIn, admin.State);
        _ = session.Compliance.Received(1).AcknowledgePrivacyNoticeAsync(PrivacyNoticeText.Version, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task ServerWithAnotherVersion_SignIn_RecordsNothing(int offset)
    {
        ISocketSession session = this.QueueSignIn(mustChange: false, acknowledged: 0);
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(PrivacyNoticeText.Version + offset, 0)));
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.False(admin.CanShowPrivacyNotice);

        OpStatus status = await admin.AcknowledgePrivacyNoticeAsync();

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.Null(this._vault.Local);
        _ = session.Compliance.DidNotReceive().AcknowledgePrivacyNoticeAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ServerWithAnotherVersion_Restore_RecordsNothing()
    {
        this._vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "nxs_rotated",
                s_organization,
                s_member,
                s_deviceSession,
                "Owner",
                ["*"])));
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(PrivacyNoticeText.Version + 1, PrivacyNoticeText.Version)));
        this._factory.Enqueue(session);
        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.False(admin.CanShowPrivacyNotice);
        Assert.Equal(OpStatus.Invalid, await admin.AcknowledgePrivacyNoticeAsync());
        _ = session.Compliance.DidNotReceive().AcknowledgePrivacyNoticeAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    private AdminSession Create()
    {
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(
            options,
            "admin.example.com",
            this._factory,
            this._vault,
            this._lock,
            this._time,
            InMemoryServerKeyStore.ConfiguredTrust(options));
        this._created.Add(admin);
        return admin;
    }

    private ISocketSession QueueSignIn(bool mustChange, int acknowledged)
    {
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SignInWithPasswordOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "nxs_signin",
                s_organization,
                s_member,
                s_deviceSession,
                "Owner",
                ["*"],
                mustChange,
                string.Empty)));
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(PrivacyNoticeText.Version, acknowledged)));
        _ = session.DeviceSessions.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        this._factory.Enqueue(session);
        return session;
    }
}
