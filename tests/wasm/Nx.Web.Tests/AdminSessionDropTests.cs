// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
using Nx.Web.Layout;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>The socket client cancels a pending request when the connection drops; the portal must survive that.</summary>
public sealed class AdminSessionDropTests : IAsyncLifetime
{
    private static readonly Guid s_member = Guid.CreateVersion7();
    private static readonly Guid s_deviceSession = Guid.CreateVersion7();

    private readonly List<AdminSession> _created = [];
    private readonly InMemoryVault _vault = new();
    private readonly SessionFactoryFake _factory = new();
    private readonly RecordingLock _lock = new();
    private readonly CountingTimeProvider _time = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("resume")]
    [InlineData("notice")]
    public async Task DropDuringStart_KeepsTheTokenAndTheNextAttemptRestores(string during)
    {
        this.Store();
        this._factory.Enqueue(Dropping(during));
        this._factory.Enqueue(Resuming());
        AdminSession admin = this.Create();

        await admin.StartAsync().ConfigureAwait(true);

        Assert.True(admin.IsOffline);
        Assert.Equal(0, this._vault.ClearCount);
        await this.UntilAsync(() => this._time.Timers == 1).ConfigureAwait(true);
        this._time.Advance(TimeSpan.FromSeconds(1));
        await this.UntilAsync(() => admin.State == AdminState.SignedIn).ConfigureAwait(true);
        Assert.False(admin.IsOffline);
        Assert.Equal(0, this._vault.ClearCount);
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("resume")]
    [InlineData("notice")]
    public async Task DropDuringAReconnect_TheNextAttemptRestores(string during)
    {
        (AdminSession admin, ISocketSession first) = await this.StartSignedInAsync().ConfigureAwait(true);
        this._factory.Enqueue(Dropping(during));
        this._factory.Enqueue(Resuming());

        await this.DropAsync(first).ConfigureAwait(true);
        await this.UntilAsync(() => this._time.Timers == 2).ConfigureAwait(true);
        Assert.True(admin.IsOffline);
        this._time.Advance(TimeSpan.FromSeconds(1));

        await this.UntilAsync(() => !admin.IsOffline).ConfigureAwait(true);
        Assert.Equal(3, this._factory.Created);
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.Equal(0, this._vault.ClearCount);
    }

    [Fact]
    public async Task RepeatedDrops_FollowTheBackoff()
    {
        this.Store();
        for (int i = 0; i < 4; i++)
        {
            this._factory.Enqueue(Dropping("resume"));
        }

        AdminSession admin = this.Create();
        await admin.StartAsync().ConfigureAwait(true);

        int timers = 0;
        foreach (int seconds in new[] { 1, 2, 5 })
        {
            timers++;
            int created = this._factory.Created;
            await this.UntilAsync(() => this._time.Timers == timers).ConfigureAwait(true);
            this._time.Advance(TimeSpan.FromSeconds(seconds) - TimeSpan.FromMilliseconds(1));
            Assert.Equal(created, this._factory.Created);
            this._time.Advance(TimeSpan.FromMilliseconds(1));
            await this.UntilAsync(() => this._factory.Created == created + 1).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ConnectionGoneRightAfterARestore_WaitsBeforeTheNextAttempt()
    {
        this.Store();
        ISocketSession dead = Resuming();
        _ = dead.IsNegotiated.Returns(false);
        this._factory.Enqueue(Dropping("resume"));
        this._factory.Enqueue(dead);
        AdminSession admin = this.Create();
        await admin.StartAsync().ConfigureAwait(true);
        await this.UntilAsync(() => this._time.Timers == 1).ConfigureAwait(true);

        this._time.Advance(TimeSpan.FromSeconds(1));
        await this.UntilAsync(() => this._time.Timers == 2).ConfigureAwait(true);

        Assert.Equal(2, this._factory.Created);
    }

    [Theory]
    [InlineData("sign-out")]
    [InlineData("revocation")]
    [InlineData("other tab")]
    [InlineData("disposal")]
    public async Task StoppingWhileAReconnectIsPending_EndsTheLoop(string how)
    {
        (AdminSession admin, ISocketSession first) = await this.StartSignedInAsync().ConfigureAwait(true);
        Action<SessionRevokeReason>? revoke = null;
        foreach (NSubstitute.Core.ICall call in first.DeviceSessions.ReceivedCalls())
        {
            object?[] arguments = call.GetArguments();
            revoke = arguments.Length == 1 && arguments[0] is Action<SessionRevokeReason> callback ? callback : revoke;
        }

        CancellationToken pendingToken = default;
        TaskCompletionSource<SessionAuthOutcome> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ISocketSession second = SessionFactoryFake.NewSession();
        _ = second.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                pendingToken = call.Arg<CancellationToken>();
                return pending.Task.WaitAsync(pendingToken);
            });
        this._factory.Enqueue(second);
        await this.DropAsync(first).ConfigureAwait(true);
        await this.UntilAsync(() => pendingToken.CanBeCanceled).ConfigureAwait(true);

        switch (how)
        {
            case "sign-out":
                await admin.SignOutAsync().ConfigureAwait(true);
                break;
            case "revocation":
                revoke!(SessionRevokeReason.AdminRevoked);
                break;
            case "other tab":
                this._vault.SimulateRemovedByOtherTab();
                break;
            default:
                await admin.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                break;
        }

        Assert.True(pendingToken.IsCancellationRequested);
        _ = pending.TrySetResult(AuthOk());
        this._time.Advance(TimeSpan.FromMinutes(10));
        await Task.Delay(75).ConfigureAwait(true);
        Assert.Equal(2, this._factory.Created);
        Assert.Equal(1, this._time.Timers);
        if (how != "disposal")
        {
            Assert.Equal(AdminState.SignedOut, admin.State);
            Assert.Null(this._vault.Local);
        }
    }

    [Fact]
    public async Task DropWhileSigningOut_StillClearsTheStoredSignIn()
    {
        (AdminSession admin, ISocketSession first) = await this.StartSignedInAsync().ConfigureAwait(true);
        _ = first.DeviceSessions.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromCanceled<OpStatus>(new CancellationToken(canceled: true)));

        await admin.SignOutAsync().ConfigureAwait(true);

        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Null(this._vault.Local);
    }

    [Fact]
    public async Task DropDuringAFormRequest_IsAnUnansweredRequest()
    {
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromCanceled<SignInWithPasswordOutcome>(new CancellationToken(canceled: true)));
        this._factory.Enqueue(session);
        ISocketSession next = SessionFactoryFake.NewSession();
        _ = next.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SignInWithPasswordOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_signin", Guid.CreateVersion7(), s_member, s_deviceSession, "Owner", ["owner"], ["*"], true, string.Empty)));
        _ = next.DeviceSessions.ChangeOwnPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromCanceled<PasswordWriteSnapshot>(new CancellationToken(canceled: true)));
        this._factory.Enqueue(next);
        AdminSession admin = this.Create();
        await admin.StartAsync().ConfigureAwait(true);

        SignInResult dropped = await admin.SignInAsync("acme", "o@acme.vn", "temp", remember: true).ConfigureAwait(true);
        _ = await admin.SignInAsync("acme", "o@acme.vn", "temp", remember: true).ConfigureAwait(true);
        (OpStatus change, _) = await admin.ChangePasswordAsync("temp", "new-secret-1").ConfigureAwait(true);

        Assert.Equal(SignInProblem.Unreachable, dropped.Problem);
        Assert.Equal(OpStatus.Unavailable, change);
        Assert.Equal(AdminState.MustChangePassword, admin.State);
    }

    [Fact]
    public async Task DropDuringTheFirstResumeAfterTheKeyIsConfirmed_StillReconnects()
    {
        this.Store();
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", OrganizationSlug = "acme" };
        IServerKeyProbe probe = Substitute.For<IServerKeyProbe>();
        _ = probe.ProbeAsync(Arg.Any<Uri>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerKeyProbeResult(ServerProbeStatus.TofuConfirmationRequired, new string('b', 64), "nx.example.com:443")));
        ServerTrust trust = new(options, ServerSelectionFixture.Create(options), new InMemoryServerKeyStore(), probe, this._time);
        this._factory.Enqueue(Dropping("resume"));
        this._factory.Enqueue(Resuming());
        AdminSession admin = new(options, "admin.example.com", this._factory, this._vault, new RecordingLock(), this._time, trust);
        this._created.Add(admin);
        await admin.StartAsync().ConfigureAwait(true);

        await admin.ConfirmServerKeyAsync().ConfigureAwait(true);
        await this.UntilAsync(() => this._time.Timers == 1).ConfigureAwait(true);
        this._time.Advance(TimeSpan.FromSeconds(1));

        await this.UntilAsync(() => admin.State == AdminState.SignedIn).ConfigureAwait(true);
    }

    [Fact]
    public async Task DropDuringTheKeyProbe_IsUnreachableNotAFailedStart()
    {
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", OrganizationSlug = "acme" };
        IServerKeyProbe probe = Substitute.For<IServerKeyProbe>();
        _ = probe.ProbeAsync(Arg.Any<Uri>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromCanceled<ServerKeyProbeResult>(new CancellationToken(canceled: true)));
        ServerTrust trust = new(options, ServerSelectionFixture.Create(options), new InMemoryServerKeyStore(), probe, this._time);

        await trust.ResolveAsync().ConfigureAwait(true);

        Assert.Equal(ServerTrustState.Unreachable, trust.State);
    }

    [Theory]
    [InlineData("other tab")]
    [InlineData("disposal")]
    public async Task StoppingWhileTheStartResumeIsPending_EndsIt(string how)
    {
        this.Store();
        CancellationToken pendingToken = default;
        TaskCompletionSource<SessionAuthOutcome> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                pendingToken = call.Arg<CancellationToken>();
                return pending.Task.WaitAsync(pendingToken);
            });
        this._factory.Enqueue(session);
        AdminSession admin = this.Create();
        Task start = admin.StartAsync();
        await this.UntilAsync(() => pendingToken.CanBeCanceled).ConfigureAwait(true);

        if (how == "other tab")
        {
            this._vault.SimulateRemovedByOtherTab();
        }
        else
        {
            await admin.DisposeAsync().ConfigureAwait(true);
        }

        await start.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.True(pendingToken.IsCancellationRequested);
        Assert.Equal(1, this._factory.Created);
        Assert.Equal(how == "disposal", this._vault.Local is not null);
    }

    [Theory]
    [InlineData("this tab")]
    [InlineData("other tab, event delivered")]
    [InlineData("other tab, event not yet delivered")]
    public async Task SignOutAfterTheResumeReply_LeavesTheVaultEmpty(string how)
    {
        this.Store();
        AdminSession admin = this.Create();
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                if (how == "this tab")
                {
                    await admin.SignOutAsync().ConfigureAwait(false);
                }
                else if (how == "other tab, event delivered")
                {
                    this._vault.SimulateRemovedByOtherTab();
                }
                else
                {
                    this._vault.Local = null;
                }

                return AuthOk();
            });
        this._factory.Enqueue(session);

        await admin.StartAsync().ConfigureAwait(true);

        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Null(this._vault.Local);
        Assert.Equal(0, this._vault.WriteCount);
        _ = await session.DeviceSessions.Received(1).RevokeDeviceSessionAsync(s_member, s_deviceSession, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await session.Received(1).DisposeAsync().ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SignOutWhileTheTokenIsBeingWritten_TakesItBackAndKeepsANewerSignIn(bool newerSignIn)
    {
        this.Store();
        AdminSession admin = this.Create();
        ISocketSession session = Resuming();
        this._factory.Enqueue(session);
        this._vault.DuringNextWrite = () => admin.SignOutAsync();
        VaultEntry newer = new("nxs_newer", "acme", s_member.ToString(), "Owner");
        if (newerSignIn)
        {
            this._vault.AfterNextWrite = () =>
            {
                this._vault.Local = newer;
                return Task.CompletedTask;
            };
        }

        await admin.StartAsync().ConfigureAwait(true);

        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Equal(newerSignIn ? newer.Token : null, this._vault.Local?.Token);
        await session.Received(1).DisposeAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task RemovalByAnotherTabArrivingAfterTheWrite_RemovesTheToken()
    {
        (AdminSession admin, _) = await this.StartSignedInAsync().ConfigureAwait(true);
        Assert.Equal("nxs_rotated", this._vault.Local!.Token);

        this._vault.RaiseRemovedByOtherTab();

        Assert.Equal(AdminState.SignedOut, admin.State);
        await this.UntilAsync(() => this._vault.Local is null).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LockWaitAbandonedWhileWriting_DisposesTheSession(bool signOut)
    {
        this.Store();
        this._lock.Abandonable = true;
        AdminSession admin = this.Create();
        ISocketSession session = Resuming();
        this._factory.Enqueue(session);
        TaskCompletionSource writing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._vault.DuringNextWrite = () =>
        {
            _ = writing.TrySetResult();
            return release.Task;
        };
        Task start = admin.StartAsync();
        await writing.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        if (signOut)
        {
            await admin.SignOutAsync().ConfigureAwait(true);
        }
        else
        {
            await admin.DisposeAsync().ConfigureAwait(true);
        }

        await start.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        release.SetResult();
        await this._lock.Body.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        // A sign-out ends the server session; a closing page keeps the stored token and revokes nothing.
        Assert.Equal(signOut ? null : "nxs_rotated", this._vault.Local?.Token);
        _ = await session.DeviceSessions.Received(signOut ? 1 : 0).RevokeDeviceSessionAsync(s_member, s_deviceSession, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await session.Received(1).DisposeAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task CancelledBetweenTheLockBodyAndItsResult_DisposesTheSession()
    {
        this.Store();
        this._lock.Abandonable = true;
        AdminSession admin = this.Create();
        ISocketSession session = Resuming();
        this._factory.Enqueue(session);
        this._lock.AfterNextBody = () => admin.DisposeAsync().AsTask();

        await admin.StartAsync().ConfigureAwait(true);

        await session.Received(1).DisposeAsync().ConfigureAwait(true);
        Assert.Equal("nxs_rotated", this._vault.Local!.Token);
    }

    [Fact]
    public async Task SignOutAfterTheNoticeReply_DoesNotAdoptTheSession()
    {
        this.Store();
        AdminSession admin = this.Create();
        ISocketSession session = Resuming();
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await admin.SignOutAsync().ConfigureAwait(false);
                return (PrivacyNoticeStatusSnapshot?)new PrivacyNoticeStatusSnapshot(1, 1, DateTimeOffset.UnixEpoch);
            });
        this._factory.Enqueue(session);

        await admin.StartAsync().ConfigureAwait(true);

        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Null(this._vault.Local);
        await session.Received(1).DisposeAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task ReconnectStoppedAfterItsReply_DoesNothingMore()
    {
        (AdminSession admin, ISocketSession first) = await this.StartSignedInAsync().ConfigureAwait(true);
        int changesAfterSignOut = 0;
        bool signedOut = false;
        admin.Changed += () => changesAfterSignOut += signedOut ? 1 : 0;
        ISocketSession second = SessionFactoryFake.NewSession();
        _ = second.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await admin.SignOutAsync().ConfigureAwait(false);
                signedOut = true;
                return AuthOk();
            });
        this._factory.Enqueue(second);

        await this.DropAsync(first).ConfigureAwait(true);
        await this.UntilAsync(() => signedOut).ConfigureAwait(true);
        await Task.Delay(75).ConfigureAwait(true);

        Assert.Equal(0, changesAfterSignOut);
    }

    [Fact]
    public async Task UnreachableChosenServer_TheChoiceCanBeReopenedAndCancelled()
    {
        this.Store();
        ServerOptions options = new() { OrganizationSlug = "acme" };
        IServerKeyProbe probe = Substitute.For<IServerKeyProbe>();
        _ = probe.ProbeAsync(Arg.Any<Uri>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerKeyProbeResult(ServerProbeStatus.TofuConfirmationRequired, new string('b', 64), "one.example.com:443")));
        ServerTrust trust = new(options, ServerSelectionFixture.Create(options), new InMemoryServerKeyStore(), probe, this._time);
        this._factory.Enqueue(Dropping("hello"));
        this._factory.Enqueue(Resuming());
        AdminSession admin = new(options, "admin.example.com", this._factory, this._vault, this._lock, this._time, trust);
        this._created.Add(admin);
        await admin.StartAsync().ConfigureAwait(true);
        _ = await admin.ChooseServerAsync("one.example.com").ConfigureAwait(true);
        await admin.ConfirmServerKeyAsync().ConfigureAwait(true);
        Assert.True(admin.CanChangeServerWhileOffline);

        admin.BeginChooseServer();
        Assert.Equal(AdminState.ChoosingServer, admin.State);
        admin.CancelChooseServer();
        Assert.Equal(AdminState.Starting, admin.State);

        await this.UntilAsync(() => this._time.Timers == 2).ConfigureAwait(true);
        this._time.Advance(TimeSpan.FromSeconds(1));
        await this.UntilAsync(() => admin.State == AdminState.SignedIn).ConfigureAwait(true);
    }

    [Fact]
    public async Task ChoosingAnotherServer_DoesNotPresentATokenOfTheOneLeft()
    {
        this.Store();
        this._vault.FailWrites = true;
        ServerOptions options = new() { OrganizationSlug = "acme" };
        IServerKeyProbe probe = Substitute.For<IServerKeyProbe>();
        _ = probe.ProbeAsync(Arg.Any<Uri>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerKeyProbeResult(ServerProbeStatus.TofuConfirmationRequired, new string('b', 64), "one.example.com:443")));
        ServerTrust trust = new(options, ServerSelectionFixture.Create(options), new InMemoryServerKeyStore(), probe, this._time);
        this._factory.Enqueue(Dropping("notice"));
        AdminSession admin = new(options, "admin.example.com", this._factory, this._vault, this._lock, this._time, trust);
        this._created.Add(admin);
        await admin.StartAsync().ConfigureAwait(true);
        _ = await admin.ChooseServerAsync("one.example.com").ConfigureAwait(true);
        await admin.ConfirmServerKeyAsync().ConfigureAwait(true);
        admin.BeginChooseServer();

        _ = await admin.ChooseServerAsync("two.example.com").ConfigureAwait(true);
        Assert.False(admin.IsOffline);
        this._vault.FailWrites = false;
        this._vault.Local = new VaultEntry("nxs_two", "acme", s_member.ToString(), "Owner");
        ISocketSession other = Resuming();
        this._factory.Enqueue(other);
        await admin.ConfirmServerKeyAsync().ConfigureAwait(true);

        _ = await other.DeviceSessions.Received(1).AuthenticateSessionAsync("nxs_two", Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ResumeReplyWhileSignOutIsStillRevoking_IsNotWritten()
    {
        (AdminSession admin, ISocketSession first) = await this.StartSignedInAsync().ConfigureAwait(true);
        TaskCompletionSource<OpStatus> revoke = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = first.DeviceSessions.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(revoke.Task);
        Task? signOut = null;
        ISocketSession second = SessionFactoryFake.NewSession();
        _ = second.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                signOut = admin.SignOutAsync();
                return Task.FromResult(AuthOk());
            });
        this._factory.Enqueue(second);
        int written = this._vault.WriteCount;

        await this.DropAsync(first).ConfigureAwait(true);
        await this.UntilAsync(() => signOut is not null).ConfigureAwait(true);
        await Task.Delay(75).ConfigureAwait(true);

        Assert.Equal(written, this._vault.WriteCount);
        revoke.SetResult(OpStatus.Ok);
        await signOut!.ConfigureAwait(true);
        Assert.Null(this._vault.Local);
    }

    [Fact]
    public async Task SplashButton_AsksForAnotherServer()
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddSingleton(new Nx.Web.Services.PortalBrand());
        ServiceProvider provider = services.BuildServiceProvider();
        await using ConfiguredAsyncDisposable scope = provider.ConfigureAwait(true);
        using ButtonRenderer renderer = new(provider, NullLoggerFactory.Instance, "splash-change-server");
        int clicks = 0;
        ParameterView parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(Splash.OnChangeServer)] = EventCallback.Factory.Create(this, () => clicks++),
        });
        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderAsync<Splash>(parameters)).ConfigureAwait(true);

        await renderer.ClickAsync().ConfigureAwait(true);

        Assert.Equal(1, clicks);
    }

    private static SessionAuthOutcome AuthOk()
        => new(OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), s_member, s_deviceSession, "Owner", ["owner"], ["*"]);

    private static ISocketSession Resuming()
    {
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AuthOk()));
        return session;
    }

    private static ISocketSession Dropping(string during)
    {
        ISocketSession session = Resuming();
        CancellationToken dropped = new(canceled: true);
        if (during == "hello")
        {
            _ = session.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).Returns(Task.FromCanceled<WireHelloOutcome>(dropped));
        }
        else if (during == "resume")
        {
            _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromCanceled<SessionAuthOutcome>(dropped));
        }
        else
        {
            _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromCanceled<PrivacyNoticeStatusSnapshot?>(dropped));
        }

        return session;
    }

    private void Store() => this._vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");

    private AdminSession Create()
    {
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(
            options, "admin.example.com", this._factory, this._vault, this._lock, this._time, InMemoryServerKeyStore.ConfiguredTrust(options));
        this._created.Add(admin);
        return admin;
    }

    private async Task<(AdminSession Admin, ISocketSession First)> StartSignedInAsync()
    {
        this.Store();
        ISocketSession first = Resuming();
        this._factory.Enqueue(first);
        AdminSession admin = this.Create();
        await admin.StartAsync().ConfigureAwait(true);
        Assert.Equal(AdminState.SignedIn, admin.State);
        return (admin, first);
    }

    // Drops the live connection and lets the monitor see it.
    private async Task DropAsync(ISocketSession live)
    {
        await this.UntilAsync(() => this._time.Timers == 1).ConfigureAwait(true);
        _ = live.IsNegotiated.Returns(false);
        this._time.Advance(TimeSpan.FromSeconds(3));
    }

    private async Task UntilAsync(Func<bool> condition)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "timed out");
            await Task.Delay(1).ConfigureAwait(true);
        }
    }

    private sealed class CountingTimeProvider : FakeTimeProvider
    {
        private int _timers;

        public int Timers => Volatile.Read(ref this._timers);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            _ = Interlocked.Increment(ref this._timers);
            return timer;
        }
    }
}
