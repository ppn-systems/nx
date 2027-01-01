// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Web.Layout;
using Nx.Web.ViewModels.Session;
using NSubstitute;
using Xunit;

namespace Nx.Web.Tests.Session;

public sealed class PrivacyNoticeGateTests : AdminSessionFixture
{
    private readonly FakeTimeProvider _time = new();

    [Fact]
    public async Task SignIn_NoticeNotAcknowledged_StateIsPrivacyNoticeRequired_VaultNotWritten()
    {
        _ = this.QueueSignIn(mustChange: false, acknowledged: 0);
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        Assert.True(result.IsOk);
        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.Equal(PrivacyNoticeText.CurrentVersion, admin.PrivacyNoticeVersion);
        Assert.Null(this.Vault.Local);
        Assert.Null(this.Vault.SessionStore);
    }

    [Fact]
    public async Task SignIn_NoticeAcknowledged_GoesStraightToSignedIn()
    {
        _ = this.QueueSignIn(mustChange: false, acknowledged: PrivacyNoticeText.CurrentVersion);
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        Assert.True(result.IsOk);
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.NotNull(this.Vault.Local);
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
        Assert.Equal("nxs_signin", this.Vault.Local!.Token);
        _ = session.Compliance.Received(1).AcknowledgePrivacyNoticeAsync(PrivacyNoticeText.CurrentVersion, Arg.Any<CancellationToken>());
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
        Assert.Null(this.Vault.Local);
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
        Assert.Null(this.Vault.Local);

        _ = await admin.AcknowledgePrivacyNoticeAsync();
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.Equal("nxs_signin", this.Vault.Local!.Token);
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
        Assert.Null(this.Vault.Local);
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
        Assert.Null(this.Vault.Local);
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
        Assert.Null(this.Vault.Local);
        Assert.Null(this.Vault.SessionStore);
    }

    [Fact]
    public async Task UnacknowledgedOnRestore_ReturnsToNoticeGate()
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession session = FakeSocketSessionFactory.NewSession();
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
        // This member never acknowledged the current version.
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(PrivacyNoticeText.CurrentVersion, 0)));
        this.Factory.Enqueue(session);

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.Equal(PrivacyNoticeText.CurrentVersion, admin.PrivacyNoticeVersion);

        OpStatus status = await admin.AcknowledgePrivacyNoticeAsync();
        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(AdminState.SignedIn, admin.State);
        _ = session.Compliance.Received(1).AcknowledgePrivacyNoticeAsync(PrivacyNoticeText.CurrentVersion, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ServerWithAnotherVersion_SignIn_RecordsNothing(int offset)
    {
        ISocketSession session = this.QueueSignIn(mustChange: false, acknowledged: 0);
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(PrivacyNoticeText.CurrentVersion + offset, 0)));
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.False(admin.CanShowPrivacyNotice);

        OpStatus status = await admin.AcknowledgePrivacyNoticeAsync();

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.Null(this.Vault.Local);
        _ = session.Compliance.DidNotReceive().AcknowledgePrivacyNoticeAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ServerWithAnotherVersion_Restore_RecordsNothing()
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession session = FakeSocketSessionFactory.NewSession();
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
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(PrivacyNoticeText.CurrentVersion + 1, PrivacyNoticeText.CurrentVersion)));
        this.Factory.Enqueue(session);
        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        Assert.False(admin.CanShowPrivacyNotice);
        Assert.Equal(OpStatus.Invalid, await admin.AcknowledgePrivacyNoticeAsync());
        _ = session.Compliance.DidNotReceive().AcknowledgePrivacyNoticeAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task Form_OffersAcceptanceOnlyForTheTextThePortalCarries(int offset, bool offered)
    {
        ISocketSession session = this.QueueSignIn(mustChange: false, acknowledged: 0);
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(PrivacyNoticeText.CurrentVersion + offset, 0)));
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: true);

        ServiceCollection services = PortalPageHarness.Services(admin, this._time, new FixedNavigation(), new RecordingJs());
        _ = services.AddSingleton(new Nx.Web.Services.PortalBrand());
        ServiceProvider provider = services.BuildServiceProvider();
        await using ConfiguredAsyncDisposable provided = provider.ConfigureAwait(true);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        await using ConfiguredAsyncDisposable rendering = renderer.ConfigureAwait(true);
        string page = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            HtmlRootComponent root = await renderer.RenderComponentAsync<PrivacyNoticeForm>().ConfigureAwait(true);
            await root.QuiescenceTask.ConfigureAwait(true);
            return root.ToHtmlString();
        }).ConfigureAwait(true);

        Assert.Equal(offered, page.Contains("id=\"pn-accept\"", StringComparison.Ordinal));
        Assert.Equal(offered, page.Contains("id=\"pn-continue\"", StringComparison.Ordinal));
        Assert.Equal(!offered, page.Contains("id=\"pn-reload\"", StringComparison.Ordinal));
        Assert.Contains("id=\"pn-sign-out\"", page, StringComparison.Ordinal);
    }

    private AdminSession Create() => this.Create(this.Factory, this._time);

    private ISocketSession QueueSignIn(bool mustChange, int acknowledged)
    {
        ISocketSession session = this.QueueSignIn(mustChange);
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(PrivacyNoticeText.CurrentVersion, acknowledged)));
        return session;
    }
}
