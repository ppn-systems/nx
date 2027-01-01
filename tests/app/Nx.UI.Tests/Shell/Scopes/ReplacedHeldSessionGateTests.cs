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
using Nx.UI.Core.Localization;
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

/// <summary>A held session that is replaced takes its notice off the screen; the newer one's notice is shown and works.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; each shell is disposed by the test.")]
public sealed class ReplacedHeldSessionGateTests
{
    private const string OldScope = "0123456789abcdef";
    private const string NewScope = "fedcba9876543210";

    private static readonly TimeSpan s_signalWait = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly PrivacyNoticeGateViewModelTests.MemoryAckStore _acks = new();
    private readonly NoticeClient _oldClient = new();
    private readonly NoticeClient _newClient = new();
    private readonly Clients _clients = new();
    private readonly Queue<IWorkspaceSession> _signIns = new();
    private IWorkspaceSession? _restored;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SignInReplacingAHeldSignIn_ShowsTheNoticeOfTheNewerOne(bool connected)
    {
        ConnectedSessionProbe older = this.Probe(OldScope, _oldClient);
        ConnectedSessionProbe newer = this.Probe(NewScope, _newClient, connected);

        // A sign-out waiting for the network: the replaced session and its client are still there.
        _ = ((ISessionConnectionWorkspaceSession)older.Session).SignOutAsync(Arg.Any<CancellationToken>())
            .Returns(new TaskCompletionSource().Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, older).ConfigureAwait(true);
            await this.SignInAsync(shell, newer).ConfigureAwait(true);

            await this.AcceptAsync(shell).ConfigureAwait(true);

            Assert.Equal(NewScope, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.False(shell.PrivacyNotice.IsBlocking);
            Assert.Equal(0, _oldClient.Acknowledgements);
            Assert.Equal(1, _newClient.Acknowledgements);
        }
    }

    [Fact]
    public async Task RestoreAfterAHeldSignIn_WaitsForItsGate()
    {
        ConnectedSessionProbe signedIn = this.Probe(OldScope, _oldClient);
        ConnectedSessionProbe restored = this.Probe(NewScope, _newClient);
        _restored = restored.Session;
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, signedIn).ConfigureAwait(true);
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Assert.Equal(0, _newClient.StatusReads);

            // The sign-in's own notice; only then the one of the restored account, which stays off the screen.
            await this.AcceptAsync(shell).ConfigureAwait(true);
            Assert.Equal(OldScope, shell.ActiveWorkspace?.Account.ScopeKey);
            await this.AcceptAsync(shell).ConfigureAwait(true);

            Assert.Equal(OldScope, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.Equal(2, shell.Servers.Count);
            Assert.Equal(1, _oldClient.Acknowledgements);
            Assert.Equal(1, _newClient.Acknowledgements);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SignInReplacingAHeldRestore_ShowsTheNoticeOfTheSignIn(bool connected)
    {
        ConnectedSessionProbe restored = this.Probe(OldScope, _oldClient, connected);
        ConnectedSessionProbe signedIn = this.Probe(NewScope, _newClient);
        _restored = restored.Session;
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Task signIn = this.SignInAsync(shell, signedIn);
            await signIn.WaitAsync(s_signalWait).ConfigureAwait(true);

            await restored.Disposed.WaitAsync(s_signalWait).ConfigureAwait(true);
            await this.AcceptAsync(shell).ConfigureAwait(true);
            _time.Advance(TimeSpan.FromSeconds(15));

            Assert.Equal(NewScope, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.False(shell.PrivacyNotice.IsBlocking);
            Assert.Equal(0, _oldClient.Acknowledgements);
            Assert.Equal(1, _newClient.Acknowledgements);
        }
    }

    [Fact]
    public async Task LateStatusOfAReplacedRestore_DoesNotTakeTheGateBack()
    {
        TaskCompletionSource<PrivacyNoticeStatus?> status = new();
        _oldClient.HeldStatus = status.Task;
        ConnectedSessionProbe restored = this.Probe(OldScope, _oldClient);
        ConnectedSessionProbe signedIn = this.Probe(NewScope, _newClient);
        _restored = restored.Session;
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.SignInAsync(shell, signedIn).WaitAsync(s_signalWait).ConfigureAwait(true);

            await this.AcceptAsync(shell).ConfigureAwait(true);
            status.SetResult(NotAcknowledged());

            Assert.False(shell.PrivacyNotice.IsBlocking);
            Assert.Equal(NewScope, shell.ActiveWorkspace?.Account.ScopeKey);
        }
    }

    [Theory]
    [InlineData(OpStatus.Ok)]
    [InlineData(OpStatus.Unavailable)]
    public async Task AcknowledgementInFlightForTheReplacedAccount_LeavesTheNewGateAlone(OpStatus oldAnswer)
    {
        TaskCompletionSource<OpStatus> acknowledgement = new();
        _oldClient.HeldAcknowledgement = acknowledgement.Task;
        ConnectedSessionProbe signedIn = this.Probe(OldScope, _oldClient);
        ConnectedSessionProbe newer = this.Probe(NewScope, _newClient);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, signedIn).ConfigureAwait(true);
            shell.PrivacyNotice.IsAcceptChecked = true;
            Task accept = shell.PrivacyNotice.AcceptCommand.ExecuteAsync(null);
            await this.SignInAsync(shell, newer).ConfigureAwait(true);
            shell.PrivacyNotice.IsAcceptChecked = true;
            Assert.True(shell.PrivacyNotice.AcceptCommand.CanExecute(null));

            acknowledgement.SetResult(oldAnswer);
            await accept.ConfigureAwait(true);

            Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);
            Assert.False(shell.PrivacyNotice.HasError);
            Assert.Null(shell.ActiveWorkspace);
            await this.AcceptAsync(shell).ConfigureAwait(true);
            Assert.Equal(NewScope, shell.ActiveWorkspace?.Account.ScopeKey);
        }
    }

    [Fact]
    public async Task RetryInFlightForTheReplacedAccount_DoesNotTakeTheGateBack()
    {
        _oldClient.HeldStatus = Task.FromResult<PrivacyNoticeStatus?>(null);
        ConnectedSessionProbe signedIn = this.Probe(OldScope, _oldClient);
        ConnectedSessionProbe newer = this.Probe(NewScope, _newClient);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, signedIn).ConfigureAwait(true);
            Assert.Equal(PrivacyNoticeGateState.Failed, shell.PrivacyNotice.State);
            TaskCompletionSource<PrivacyNoticeStatus?> status = new();
            _oldClient.HeldStatus = status.Task;
            Task retry = shell.PrivacyNotice.RetryCommand.ExecuteAsync(null);
            await this.SignInAsync(shell, newer).ConfigureAwait(true);

            status.SetResult(NotAcknowledged());
            await retry.ConfigureAwait(true);

            await this.AcceptAsync(shell).ConfigureAwait(true);
            Assert.Equal(NewScope, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.False(shell.PrivacyNotice.IsBlocking);
        }
    }

    [Fact]
    public async Task RestoreOfAHeldSignInsAccount_IsNotAttachedOverIt()
    {
        ConnectedSessionProbe signedIn = this.Probe(OldScope, _oldClient);
        ConnectedSessionProbe restored = this.Probe(OldScope, _oldClient);
        _restored = restored.Session;
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await this.SignInAsync(shell, signedIn).ConfigureAwait(true);
            await _acks.SaveAsync(OldScope, new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, 0)).ConfigureAwait(true);

            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal(1, restored.Disposals);
            Assert.Equal(0, signedIn.Disposals);
            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.PrivacyNotice.IsBlocking);
        }
    }

    private static PrivacyNoticeStatus NotAcknowledged() => new(PrivacyNoticeContent.CurrentVersion, 0);

    private async Task AcceptAsync(AppShellViewModel shell)
    {
        Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);
        shell.PrivacyNotice.IsAcceptChecked = true;
        Assert.True(shell.PrivacyNotice.AcceptCommand.CanExecute(null));
        await shell.PrivacyNotice.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private ConnectedSessionProbe Probe(string scopeKey, NoticeClient client, bool connected = true)
    {
        ConnectedSessionProbe probe = new(
            scopeKey: scopeKey,
            state: connected ? WorkspaceConnectionState.Connected : WorkspaceConnectionState.Reconnecting);
        _clients.Register(probe.Session, client);
        return probe;
    }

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

    private AppShellViewModel CreateShell()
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
            privacyAckStore: _acks,
            privacyNoticeClients: _clients);
    }

    /// <summary>Finds the client of the newest session of a scope and forgets it when that session is released.</summary>
    private sealed class Clients : IPrivacyNoticeClientSource
    {
        private readonly Dictionary<string, (IWorkspaceSession Session, IPrivacyNoticeClient Client)> _entries = new(StringComparer.Ordinal);

        public void Register(IWorkspaceSession session, IPrivacyNoticeClient client)
            => _entries[session.Account.ScopeKey] = (session, client);

        public IPrivacyNoticeClient? Find(string scopeKey)
            => _entries.TryGetValue(scopeKey, out (IWorkspaceSession Session, IPrivacyNoticeClient Client) entry) ? entry.Client : null;

        public void Release(IWorkspaceSession session)
        {
            if (_entries.TryGetValue(session.Account.ScopeKey, out (IWorkspaceSession Session, IPrivacyNoticeClient Client) entry)
                && ReferenceEquals(entry.Session, session))
            {
                _ = _entries.Remove(session.Account.ScopeKey);
            }
        }
    }

    /// <summary>Never acknowledged; either answer can be held back.</summary>
    private sealed class NoticeClient : IPrivacyNoticeClient
    {
        public Task<PrivacyNoticeStatus?>? HeldStatus { get; set; }

        public Task<OpStatus>? HeldAcknowledgement { get; set; }

        public int Acknowledgements { get; private set; }

        public int StatusReads { get; private set; }

        public Task<PrivacyNoticeStatus?> GetStatusAsync(CancellationToken ct = default)
        {
            this.StatusReads++;
            return this.HeldStatus ?? Task.FromResult<PrivacyNoticeStatus?>(NotAcknowledged());
        }

        public Task<OpStatus> AcknowledgeAsync(int version, CancellationToken ct = default)
        {
            this.Acknowledgements++;
            return this.HeldAcknowledgement ?? Task.FromResult(OpStatus.Ok);
        }
    }
}
