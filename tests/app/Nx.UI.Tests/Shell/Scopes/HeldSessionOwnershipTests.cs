// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Sessions;
using Nx.Socket.Sessions.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Onboarding;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Shell.Scopes;

/// <summary>A session held back by the privacy notice is attached or released, exactly once.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; each shell is disposed by the test.")]
public sealed class HeldSessionOwnershipTests
{
    private static readonly TimeSpan s_signalWait = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly NoticeClient _client = new();
    private readonly Queue<IWorkspaceSession> _signIns = new();
    private IWorkspaceSession? _restored;

    [Fact]
    public async Task SignInsOverlappingASlowSignOut_DisposeEverySessionOnce()
    {
        ConnectedSessionProbe first = Probe();
        ConnectedSessionProbe second = Probe();
        ConnectedSessionProbe third = Probe();
        TaskCompletionSource signOut = new();
        SignOutReturns(first, signOut.Task);
        AppShellViewModel shell = this.CreateShell();
        await this.SignInAsync(shell, first).ConfigureAwait(true);

        Task secondSignIn = this.SignInAsync(shell, second);
        Task thirdSignIn = this.SignInAsync(shell, third);
        signOut.SetResult();
        await Task.WhenAll(secondSignIn, thirdSignIn).ConfigureAwait(true);
        await shell.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(1, first.Disposals);
        Assert.Equal(1, second.Disposals);
        Assert.Equal(1, third.Disposals);
    }

    [Fact]
    public async Task RestoreAfterAHeldSignIn_DoesNotTakeTheHold()
    {
        ConnectedSessionProbe signedIn = Probe();
        ConnectedSessionProbe restored = new(scopeKey: "fedcba9876543210");
        _restored = restored.Session;
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, signedIn).ConfigureAwait(true);
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal(0, signedIn.Disposals);
            Assert.Equal(0, restored.Disposals);
        }

        Assert.Equal(1, signedIn.Disposals);
        Assert.Equal(1, restored.Disposals);
    }

    [Fact]
    public async Task EvaluationEndingAfterTheShellWasDisposed_ReleasesTheSession()
    {
        ConnectedSessionProbe late = Probe();
        TaskCompletionSource<PrivacyNoticeStatus?> status = new();
        _client.Held = status.Task;
        AppShellViewModel shell = this.CreateShell();
        Task signIn = this.SignInAsync(shell, late);

        await shell.DisposeAsync().ConfigureAwait(true);
        Assert.Equal(0, late.Disposals);
        status.SetResult(NotAcknowledged());
        await signIn.ConfigureAwait(true);

        Assert.Equal(1, late.Disposals);
    }

    [Fact]
    public async Task Declining_WhenTheSignOutThrows_StillDisposesTheSession()
    {
        ConnectedSessionProbe held = Probe();
        SignOutReturns(held, Task.FromException(new InvalidOperationException("sign-out")));
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, held).ConfigureAwait(true);

            shell.PrivacyNotice.SignOutCommand.Execute(null);
            await held.Disposed.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.Equal(1, held.Disposals);
            Assert.True(shell.IsShowingChooseServer);
            Assert.False(shell.PrivacyNotice.IsBlocking);
        }

        Assert.Equal(1, held.Disposals);
    }

    [Fact]
    public async Task SignOutThatNeverEnds_DoesNotKeepTheNextSignInFromItsNotice_NorTheSessionFromBeingDisposed()
    {
        ConnectedSessionProbe declined = Probe();
        ConnectedSessionProbe next = Probe();
        SignOutReturns(declined, new TaskCompletionSource().Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, declined).ConfigureAwait(true);
            shell.PrivacyNotice.SignOutCommand.Execute(null);

            Task nextSignIn = this.SignInAsync(shell, next);

            Assert.True(nextSignIn.IsCompletedSuccessfully);
            Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);
            Assert.Equal(0, declined.Disposals);
            _time.Advance(TimeSpan.FromSeconds(15));
            await declined.Disposed.WaitAsync(s_signalWait).ConfigureAwait(true);
            Assert.Equal(1, declined.Disposals);
            Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);
            Assert.Equal(0, next.Disposals);
        }

        Assert.Equal(1, next.Disposals);
    }

    [Fact]
    public async Task ReplacedSession_WhoseSignOutNeverEnds_DoesNotHoldUpTheNewOne()
    {
        ConnectedSessionProbe replaced = Probe();
        ConnectedSessionProbe next = Probe();
        SignOutReturns(replaced, new TaskCompletionSource().Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, replaced).ConfigureAwait(true);

            Task nextSignIn = this.SignInAsync(shell, next);

            Assert.True(nextSignIn.IsCompletedSuccessfully);
            _time.Advance(TimeSpan.FromSeconds(15));
            await replaced.Disposed.WaitAsync(s_signalWait).ConfigureAwait(true);
            Assert.Equal(1, replaced.Disposals);
            Assert.Equal(0, next.Disposals);
        }
    }

    [Fact]
    public async Task SignInWhoseEvaluationThrows_ReleasesTheSession()
    {
        ConnectedSessionProbe broken = Probe();
        AppShellViewModel shell = this.CreateShell(new ThrowingAckStore());
        await using (shell.ConfigureAwait(true))
        {
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => this.SignInAsync(shell, broken)).ConfigureAwait(true);

            Assert.Equal(1, broken.Disposals);
        }

        Assert.Equal(1, broken.Disposals);
    }

    [Fact]
    public async Task RestoreWhoseLocalCheckThrows_ReleasesTheSession()
    {
        ConnectedSessionProbe broken = Probe();
        _restored = broken.Session;
        AppShellViewModel shell = this.CreateShell(new ThrowingAckStore());
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal(1, broken.Disposals);
        }

        Assert.Equal(1, broken.Disposals);
    }

    [Fact]
    public async Task SignOut_InvalidatesTheAttachStillPendingForThatAccount()
    {
        ConnectedSessionProbe old = Probe();
        ConnectedSessionProbe pending = Probe();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(old.Session).ConfigureAwait(true);
            TaskCompletionSource closing = new();
            old.DisposalGate = closing.Task;
            Task attach = shell.AttachSessionAsync(pending.Session);

            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
            closing.SetResult();
            await attach.ConfigureAwait(true);

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingChooseServer);
            Assert.Empty(shell.Servers);
            Assert.Equal(1, old.Disposals);
            Assert.Equal(1, pending.Disposals);
        }

        Assert.Equal(1, pending.Disposals);
    }

    [Fact]
    public async Task SignOutOfAWorkspaceThatNeverEnds_StillDisposesIt()
    {
        ConnectedSessionProbe stuck = Probe();
        SignOutReturns(stuck, new TaskCompletionSource().Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(stuck.Session).ConfigureAwait(true);

            Task signOut = shell.SignOutActiveScopeCommand.ExecuteAsync(null);
            _time.Advance(TimeSpan.FromSeconds(15));
            await signOut.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.Equal(1, stuck.Disposals);
            Assert.True(shell.IsShowingChooseServer);
        }
    }

    [Fact]
    public async Task PushUnregistrationThatNeverEnds_DoesNotKeepSignOutFromDisposingTheSession()
    {
        ConnectedSessionProbe stuck = new(state: WorkspaceConnectionState.Connected, registersPush: true);
        _ = ((IPushRegistrationWorkspaceSession)stuck.Session).UnregisterPushAsync(Arg.Any<CancellationToken>())
            .Returns(new TaskCompletionSource().Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(stuck.Session).ConfigureAwait(true);

            Task signOut = shell.SignOutActiveScopeCommand.ExecuteAsync(null);
            Assert.Equal(0, stuck.Disposals);
            _time.Advance(TimeSpan.FromSeconds(15));
            await signOut.WaitAsync(s_signalWait).ConfigureAwait(true);

            await ((ISessionConnectionWorkspaceSession)stuck.Session).Received(1).SignOutAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(1, stuck.Disposals);
            Assert.True(shell.IsShowingChooseServer);
        }
    }

    [Fact]
    public async Task SignInAttachingDirectly_ReleasesTheHeldSessionOfThatAccount()
    {
        ConnectedSessionProbe held = Probe();
        ConnectedSessionProbe direct = new(scopeKey: held.Session.Account.ScopeKey, state: WorkspaceConnectionState.Connected);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, held).ConfigureAwait(true);
            _client.Held = Task.FromResult<PrivacyNoticeStatus?>(Acknowledged());

            await this.SignInAsync(shell, direct).ConfigureAwait(true);
            await held.Disposed.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.Equal(1, held.Disposals);
            Assert.Equal(0, direct.Disposals);
            Assert.False(shell.PrivacyNotice.IsBlocking);
        }
    }

    [Fact]
    public async Task RestoreThatIsNotConnectedAndNotAcknowledgedLocally_LeavesTheCheckingScreen()
    {
        ConnectedSessionProbe restored = new(state: WorkspaceConnectionState.Reconnecting);
        _restored = restored.Session;
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Assert.Equal(PrivacyNoticeGateState.Checking, shell.PrivacyNotice.State);

            _time.Advance(TimeSpan.FromSeconds(15));

            Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);
        }
    }

    [Fact]
    public async Task Declining_StopsPushForTheHeldSession()
    {
        ConnectedSessionProbe held = new(state: WorkspaceConnectionState.Connected, registersPush: true);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, held).ConfigureAwait(true);

            shell.PrivacyNotice.SignOutCommand.Execute(null);
            await held.Disposed.WaitAsync(s_signalWait).ConfigureAwait(true);

            await ((IPushRegistrationWorkspaceSession)held.Session).Received(1).UnregisterPushAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HangingPushUnregistration_HasTheStoredTokenAlreadyGone(bool declining)
    {
        ConnectedSessionProbe probe = new(state: WorkspaceConnectionState.Connected, registersPush: true);
        InMemorySessionTokenVault vault = new();
        SessionLifecycle lifecycle = await SignedInLifecycleAsync(vault).ConfigureAwait(true);
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable disposal = lifecycle.ConfigureAwait(true);
        _ = ((ISessionConnectionWorkspaceSession)probe.Session).ForgetTokenAsync(Arg.Any<CancellationToken>())
            .Returns(_ => lifecycle.ForgetTokenAsync());
        _ = ((IPushRegistrationWorkspaceSession)probe.Session).UnregisterPushAsync(Arg.Any<CancellationToken>())
            .Returns(new TaskCompletionSource().Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Assert.NotNull(await vault.ReadMostRecentAsync().ConfigureAwait(true));
            if (declining)
            {
                await this.SignInAsync(shell, probe).ConfigureAwait(true);
                shell.PrivacyNotice.SignOutCommand.Execute(null);
            }
            else
            {
                await shell.AttachSessionAsync(probe.Session).ConfigureAwait(true);
                _ = shell.SignOutActiveScopeCommand.ExecuteAsync(null);
            }

            Assert.Null(await vault.ReadMostRecentAsync().ConfigureAwait(true));
            await ((ISessionConnectionWorkspaceSession)probe.Session).DidNotReceive().SignOutAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);

            _time.Advance(TimeSpan.FromSeconds(15));
            await probe.Disposed.WaitAsync(s_signalWait).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task CheckingScreen_DoesNotTakeTheGateFromALiveScope()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, Probe()).ConfigureAwait(true);
            Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);

            shell.PrivacyNotice.ShowChecking("another-scope");

            Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);
        }
    }

    private static async Task<SessionLifecycle> SignedInLifecycleAsync(ISessionTokenVault vault)
    {
        ISessionTransport transport = Substitute.For<ISessionTransport>();
        _ = transport.IsConnected.Returns(true);
        _ = transport.ConnectAsync(Arg.Any<CancellationToken>()).Returns(TransportConnectStatus.Connected);
        _ = transport.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SessionAuthReply(OpStatus.Ok, IdentityAuthFailure.None, "token", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Tôi", [], false));
        SessionLifecycle lifecycle = new(transport, vault, new SessionServer("aa", "chat.example.test:443", "wss://chat.example.test/ws/"), TimeProvider.System);
        _ = await lifecycle.SignInAsync("organization", "member@example.test", "pw", "device").ConfigureAwait(true);
        return lifecycle;
    }

    private static PrivacyNoticeStatus Acknowledged() => new(PrivacyNoticeContent.CurrentVersion, PrivacyNoticeContent.CurrentVersion);

    private static ConnectedSessionProbe Probe() => new(state: WorkspaceConnectionState.Connected);

    private static PrivacyNoticeStatus NotAcknowledged() => new(PrivacyNoticeContent.CurrentVersion, 0);

    private static void SignOutReturns(ConnectedSessionProbe probe, Task result)
        => _ = ((ISessionConnectionWorkspaceSession)probe.Session).SignOutAsync(Arg.Any<CancellationToken>()).Returns(result);

    private async Task SignInAsync(AppShellViewModel shell, ConnectedSessionProbe probe)
    {
        _signIns.Enqueue(probe.Session);
        shell.ChooseServer.ServerUrlInput = "chat.example.test";
        await shell.ChooseServer.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        shell.ChooseServer.OrganizationSlugInput = "organization";
        shell.ChooseServer.EmailInput = "member@example.test";
        shell.ChooseServer.PasswordInput = "pw";
        await shell.ChooseServer.SignInPasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private AppShellViewModel CreateShell(IPrivacyAckStore? ackStore = null)
    {
        PinnedServerEndpoint server = new()
        {
            HostKey = "chat.example.test:443",
            WebSocketUrl = "wss://chat.example.test/ws/",
            ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
        };
        IServerConnectionGateway gateway = Substitute.For<IServerConnectionGateway, ISessionRestoreGateway>();
        _ = gateway.ProbeServerAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerConnectionOutcome(true, ServerProbeStatus.TrustedPinned, server, null)));
        _ = gateway.SignInWithPasswordAsync(server, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new PasswordSignInOutcome(true, IdentityAuthFailure.None, _signIns.Dequeue())));
        ((ISessionRestoreGateway)gateway).HasOneStoredAccount(() => Task.FromResult(_restored));
        return new(
            new FakeSynchronousUIDispatcher(),
            gateway,
            new LocalizationService(),
            new FakeUserPreferencesStore(),
            new FakeStorageUsageService(_time),
            new FakeStartupRegistrationService(),
            new FakeNotificationSoundPlayer(),
            new FakeScreenCaptureService(),
            new FakeClipboardService(),
            new FakeFilePickerService(),
            _time,
            privacyAckStore: ackStore ?? new PrivacyNoticeGateViewModelTests.MemoryAckStore(),
            privacyNoticeClients: new PrivacyNoticeGateViewModelTests.Source(_client));
    }

    /// <summary>Never acknowledged; the status answer can be held back.</summary>
    private sealed class NoticeClient : IPrivacyNoticeClient
    {
        public Task<PrivacyNoticeStatus?>? Held { get; set; }

        public Task<PrivacyNoticeStatus?> GetStatusAsync(CancellationToken ct = default)
            => this.Held ?? Task.FromResult<PrivacyNoticeStatus?>(NotAcknowledged());

        public Task<OpStatus> AcknowledgeAsync(int version, CancellationToken ct = default) => Task.FromResult(OpStatus.Ok);
    }

    private sealed class ThrowingAckStore : IPrivacyAckStore
    {
        public Task<PrivacyAckRecord?> GetAsync(string scopeKey, CancellationToken ct = default)
            => Task.FromException<PrivacyAckRecord?>(new InvalidOperationException("store"));

        public Task SaveAsync(string scopeKey, PrivacyAckRecord record, CancellationToken ct = default) => Task.CompletedTask;
    }
}
