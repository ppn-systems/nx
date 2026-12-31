// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Avalonia.Controls;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Shell;

[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class PrivacyNoticeGateHeadlessTests
{
    private const string Scope = "0123456789abcdef";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
    private readonly PrivacyNoticeGateViewModelTests.MemoryAckStore _store = new();
    private readonly PrivacyNoticeGateViewModelTests.FakeClient _client = new();
    private readonly CountingClient _counting;

    public PrivacyNoticeGateHeadlessTests() => this._counting = new CountingClient(this._client);

    /// <summary>Delegates to the fake client and signals every status query, so "a re-check ran" is observable without sleeping.</summary>
    private sealed class CountingClient(PrivacyNoticeGateViewModelTests.FakeClient inner) : IPrivacyNoticeClient
    {
        private TaskCompletionSource _nextStatusQuery = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _statusQueries;

        public int StatusQueries => Volatile.Read(ref this._statusQueries);

        /// <summary>Arms and returns a task completed by the next status query.</summary>
        public Task ArmNextStatusQuery()
        {
            TaskCompletionSource next = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref this._nextStatusQuery, next);
            return next.Task;
        }

        public Task<PrivacyNoticeStatus?> GetStatusAsync(CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref this._statusQueries);
            _ = Volatile.Read(ref this._nextStatusQuery).TrySetResult();
            return inner.GetStatusAsync(ct);
        }

        public Task<OpStatus> AcknowledgeAsync(int version, CancellationToken ct = default) => inner.AcknowledgeAsync(version, ct);
    }

    [Fact]
    public async Task FreshSignIn_NotAcknowledged_BlocksUntilAccepted()
    {
        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 0);
        IWorkspaceSession session = CreateSession();
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = this.CreateShell(new Gateway(session));
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    _ = HeadlessWindows.Track(new Window { Content = view });
                    await SignInAsync(shell).ConfigureAwait(true);

                    Assert.Null(shell.ActiveWorkspace);
                    Assert.True(shell.IsShowingChooseServer);
                    Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);
                    Assert.True(shell.PrivacyNotice.IsBlocking);
                    PrivacyNoticeGateView gate = view.GetLogicalDescendants().OfType<PrivacyNoticeGateView>().Single();
                    Assert.True(gate.IsVisible);
                    _ = await session.DidNotReceive().LoadRoomsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
                    _ = await session.DidNotReceive().LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
                    Assert.Empty(_client.Acknowledged);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task AcceptAfterTicking_AttachesWorkspaceAndHidesOverlay()
    {
        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 0);
        IWorkspaceSession session = CreateSession();
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = this.CreateShell(new Gateway(session));
                await using (shell.ConfigureAwait(true))
                {
                    await SignInAsync(shell).ConfigureAwait(true);
                    shell.PrivacyNotice.IsAcceptChecked = true;
                    await shell.PrivacyNotice.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);
                    await WaitUntilAsync(shell, () => shell.ActiveWorkspace is not null).ConfigureAwait(true);

                    Assert.Same(session, shell.ActiveWorkspace!.Session);
                    Assert.False(shell.IsShowingChooseServer);
                    Assert.False(shell.PrivacyNotice.IsBlocking);
                    Assert.Equal([PrivacyNoticeContent.CurrentVersion], _client.Acknowledged);
                    Assert.Equal(new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, _time.GetUtcNow().ToUnixTimeMilliseconds()), await _store.GetAsync(Scope).ConfigureAwait(true));
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task VersionBump_AttachedWorkspaceIsBlockedAgainOnReconnect()
    {
        await _store.SaveAsync(Scope, new PrivacyAckRecord(1, 5)).ConfigureAwait(true);
        IWorkspaceSession session = CreateSession();
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = this.CreateShell(new Gateway(session), appVersion: 2);
                await using (shell.ConfigureAwait(true))
                {
                    // App carries v2, the local record only covers v1: the restore is held until the server answers.
                    _client.Status = new PrivacyNoticeStatus(2, 1);
                    await shell.RestoreLastSessionAsync().ConfigureAwait(true);
                    connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
                    await WaitUntilAsync(shell.PrivacyNotice, () => shell.PrivacyNotice.State == PrivacyNoticeGateState.Required).ConfigureAwait(true);

                    Assert.Empty(_client.Acknowledged);
                    shell.PrivacyNotice.IsAcceptChecked = true;
                    await shell.PrivacyNotice.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);
                    Assert.Equal([2], _client.Acknowledged);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task OfflineAlreadyAcknowledged_RestoredWorkspaceIsNotBlocked()
    {
        await _store.SaveAsync(Scope, new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, 5)).ConfigureAwait(true);
        IWorkspaceSession session = CreateSession();
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = this.CreateShell(new Gateway(session));
                await using (shell.ConfigureAwait(true))
                {
                    _client.Status = null;
                    await shell.RestoreLastSessionAsync().ConfigureAwait(true);

                    Assert.NotNull(shell.ActiveWorkspace);
                    Assert.False(shell.PrivacyNotice.IsBlocking);

                    _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, PrivacyNoticeContent.CurrentVersion);
                    int queriesBefore = this._counting.StatusQueries;
                    Task statusQueried = this._counting.ArmNextStatusQuery();
                    connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

                    // The re-check runs through the synchronous dispatcher; once it has queried the server and the UI jobs drain, nothing is pending.
                    await statusQueried.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(this._counting.StatusQueries > queriesBefore);
                    Assert.False(shell.PrivacyNotice.IsBlocking);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task SignOutFromGate_KeepsLocalRecordAndScopeData()
    {
        _client.Status = new PrivacyNoticeStatus(1, 0);
        await _store.SaveAsync(Scope, new PrivacyAckRecord(0 + 1, 7)).ConfigureAwait(true);
        _client.Status = new PrivacyNoticeStatus(1, 0);
        IWorkspaceSession session = CreateSession();
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = this.CreateShell(new Gateway(session), appVersion: 1);
                await using (shell.ConfigureAwait(true))
                {
                    await SignInAsync(shell).ConfigureAwait(true);
                    Assert.True(shell.PrivacyNotice.IsBlocking);

                    shell.PrivacyNotice.SignOutCommand.Execute(null);
                    await WaitUntilAsync(shell.PrivacyNotice, () => !shell.PrivacyNotice.IsBlocking).ConfigureAwait(true);

                    await ((ISessionConnectionWorkspaceSession)session).Received(1).SignOutAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
                    await session.Received(1).DisposeAsync().ConfigureAwait(true);
                    Assert.True(shell.IsShowingChooseServer);
                    Assert.Null(shell.ActiveWorkspace);
                    Assert.Equal(new PrivacyAckRecord(1, 7), await _store.GetAsync(Scope).ConfigureAwait(true));
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    /// <summary>Awaits <paramref name="condition"/> becoming true, re-evaluated on every <c>PropertyChanged</c> of <paramref name="source"/> (no polling).</summary>
    private static async Task WaitUntilAsync(INotifyPropertyChanged source, Func<bool> condition)
    {
        TaskCompletionSource signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (condition())
            {
                _ = signal.TrySetResult();
            }
        }

        source.PropertyChanged += OnChanged;
        try
        {
            // Subscribe first, then test: the condition either already holds or its change event is still to come.
            if (!condition())
            {
                await signal.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }
        }
        finally
        {
            source.PropertyChanged -= OnChanged;
        }

        Assert.True(condition());
    }

    private static async Task SignInAsync(AppShellViewModel shell)
    {
        shell.ChooseServer.ServerUrlInput = "chat.example.test";
        await shell.ChooseServer.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        shell.ChooseServer.OrganizationSlugInput = "organization";
        shell.ChooseServer.EmailInput = "member@example.test";
        shell.ChooseServer.PasswordInput = "pw";
        await shell.ChooseServer.SignInPasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private AppShellViewModel CreateShell(IServerConnectionGateway gateway, int appVersion = PrivacyNoticeContent.CurrentVersion)
        => new(
            new SynchronousUIDispatcher(),
            gateway,
            new LocalizationService(),
            new InMemoryUserPreferencesStore(),
            new SimulatedStorageUsageService(_time),
            new InMemoryStartupRegistrationService(),
            new InMemoryNotificationService(),
            new InMemoryScreenCaptureService(),
            new InMemoryClipboardService(),
            new InMemoryFilePickerService(),
            _time,
            privacyAckStore: _store,
            privacyNoticeClients: new PrivacyNoticeGateViewModelTests.Source(this._counting),
            privacyNoticeVersion: appVersion);

    private static IWorkspaceSession CreateSession()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, IPushRegistrationWorkspaceSession, ISessionConnectionWorkspaceSession>();
        _ = session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = Scope,
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
            DisplayName = "Tôi",
        });
        _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
        _ = ((ISessionConnectionWorkspaceSession)session).SignOutAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _ = ((IPushRegistrationWorkspaceSession)session).UnregisterPushAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        return session;
    }

    private sealed class Gateway(IWorkspaceSession session) : IServerConnectionGateway, ISessionRestoreGateway
    {
        public Task<ServerConnectionOutcome> ProbeServerAsync(string rawServerInput, CancellationToken ct = default)
            => Task.FromResult(new ServerConnectionOutcome(
                true,
                ServerProbeStatus.TrustedPinned,
                new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                },
                null));

        public Task<PinnedServerEndpoint> TrustAndPinHostAsync(PinnedServerEndpoint pendingServer, CancellationToken ct = default)
            => Task.FromResult(pendingServer);

        public Task<PasswordSignInOutcome> SignInWithPasswordAsync(
            PinnedServerEndpoint server,
            string organizationSlug,
            string email,
            string password,
            CancellationToken ct = default)
            => Task.FromResult(new PasswordSignInOutcome(true, IdentityAuthFailure.None, session));

        public Task<IReadOnlyList<string>> ListStoredAccountsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>([session.Account.ScopeKey]);

        public Task<AccountRestore> TakeStoredAccountAsync(string scopeKey, CancellationToken ct = default)
            => Task.FromResult(new AccountRestore(AccountRestoreStatus.NoStoredSignIn));

        public TimeSpan PauseBeforeRetry(int attempt) => TimeSpan.FromSeconds(1);

        public Task<AccountRestore> RestoreAccountAsync(string scopeKey, CancellationToken ct = default)
            => StoredAccounts.AsRestore(Task.FromResult<IWorkspaceSession?>(session));

        public Task<IWorkspaceSession?> RestoreSessionAsync(Guid organizationId, CancellationToken ct = default)
            => Task.FromResult<IWorkspaceSession?>(null);
    }
}
