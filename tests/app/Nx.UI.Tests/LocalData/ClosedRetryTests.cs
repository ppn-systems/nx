// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.LocalData;

/// <summary>The shell's side of an account whose restore has not got through, over a gateway the test answers for.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ClosedRetryTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-0000000000c1");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero));
    private readonly Gateway _gateway = new();

    [SingleThreadFact]
    public async Task SignOutWhileTheResumeIsUnderWay_SignsOutWhatItBrings()
    {
        TaskCompletionSource<AccountRestore> late = new();
        IWorkspaceSession session = Session("a");
        _gateway.Restores("a", () => Task.FromResult(Fault("a")), () => late.Task);
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.UntilAsync(() => _gateway.Calls("a") == 2).ConfigureAwait(true);

            await shell.ClosedAccount!.SignOutCommand.ExecuteAsync(null).ConfigureAwait(true);
            late.SetResult(new AccountRestore(AccountRestoreStatus.Restored, session));
            await this.UntilAsync(() => session.ReceivedCalls().Any(static c => c.GetMethodInfo().Name == "DisposeAsync")).ConfigureAwait(true);

            AssertSignedOut(session);
            Assert.Null(shell.ActiveWorkspace);
            Assert.Empty(shell.Servers);
        }
    }

    [SingleThreadFact]
    public async Task SignOutWhoseStoredSignInCannotBeReached_IsTriedAgain_AndUnregistersPush()
    {
        IWorkspaceSession session = Session("a");
        _gateway.Restores("a", () => Task.FromResult(Fault("a")));
        _gateway.Takes.Enqueue(new AccountRestore(AccountRestoreStatus.Fault));
        _gateway.Takes.Enqueue(new AccountRestore(AccountRestoreStatus.Restored, session));
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Task signOut = shell.ClosedAccount!.SignOutCommand.ExecuteAsync(null);
            await this.UntilAsync(() => signOut.IsCompleted).ConfigureAwait(true);
            await signOut.ConfigureAwait(true);

            Assert.Empty(_gateway.Takes);
            AssertSignedOut(session);
        }
    }

    // The account is closed with no session when its resumed one has to wait behind another account's new password.
    [SingleThreadFact]
    public async Task AResumedSessionThatWaitsForTheGate_IsNotReleasedByItsOwnClosedAccount()
    {
        IWorkspaceSession first = Session("a", requiresPassword: true);
        IWorkspaceSession second = Session("b", requiresPassword: true);
        _gateway.Restores("a", () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, first)));
        _gateway.Restores("b", () => Task.FromResult(Fault("b")), () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, second)));
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.UntilAsync(() => _gateway.Calls("b") == 2).ConfigureAwait(true);
            await this.UntilAsync(static () => true).ConfigureAwait(true);

            Assert.DoesNotContain(second.ReceivedCalls(), static c => c.GetMethodInfo().Name == "DisposeAsync");
            Assert.True(shell.RequiredPassword.IsBlocking);
            shell.RequiredPassword.SignOutCommand.Execute(null);
            await this.UntilAsync(() => shell.RequiredPassword.IsBlocking
                && second.ReceivedCalls().Any(static c => c.GetMethodInfo().Name == "add_PasswordChangeRequirementEnded")).ConfigureAwait(true);
            Assert.DoesNotContain(second.ReceivedCalls(), static c => c.GetMethodInfo().Name == "DisposeAsync");
        }
    }

    [SingleThreadFact]
    public async Task ASignOutAtTheGate_LeavesTheClosedAccountBehindTheSignInScreen()
    {
        IWorkspaceSession first = Session("a", requiresPassword: true);
        _gateway.Restores("a", () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, first)));
        _gateway.Restores("b", () => Task.FromResult(Fault("b")));
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.UntilAsync(() => shell.RequiredPassword.IsBlocking).ConfigureAwait(true);

            shell.RequiredPassword.SignOutCommand.Execute(null);
            await this.UntilAsync(() => shell.IsShowingChooseServer && shell.ChooseServer.CanCancel).ConfigureAwait(true);
            shell.ChooseServer.CancelCommand.Execute(null);

            Assert.True(shell.IsShowingClosedData);
            Assert.Equal("scope-b", shell.ClosedAccount!.ScopeKey);
        }
    }

    [SingleThreadFact]
    public async Task AWaitingSessionThatIsSignedOutAtTheGate_LeavesNoClosedAccount()
    {
        IWorkspaceSession session = Session("a", requiresPassword: true);
        _gateway.Restores("a", () => Task.FromResult(Fault("a")), () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, session)));
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.UntilAsync(() => shell.RequiredPassword.IsBlocking).ConfigureAwait(true);

            shell.RequiredPassword.SignOutCommand.Execute(null);
            await this.UntilAsync(() => shell.Servers.Count == 0).ConfigureAwait(true);

            Assert.Null(shell.ClosedAccount);
        }
    }

    [SingleThreadFact]
    public async Task AWaitingSessionThatEndsAtTheGate_LeavesNoClosedAccount()
    {
        IWorkspaceSession session = Session("a", requiresPassword: true);
        List<Action> ended = [];
        ((ISessionConnectionWorkspaceSession)session)
            .When(static c => c.SessionEnded += Arg.Any<Action>())
            .Do(call => ended.Add(call.Arg<Action>()));
        _gateway.Restores("a", () => Task.FromResult(Fault("a")), () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, session)));
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.UntilAsync(() => shell.RequiredPassword.IsBlocking).ConfigureAwait(true);

            ended.ForEach(static end => end());
            await this.UntilAsync(() => shell.Servers.Count == 0).ConfigureAwait(true);

            Assert.Null(shell.ClosedAccount);
        }
    }

    // Past the limit of the store, with a text of its own and without.
    [SingleThreadFact]
    public Task ALargeUnsentFileWithAText_IsWrittenWholeAtAClose_AndItsRowGoesWhenDiscarded()
        => this.LargeFileAsync("chưa gửi");

    [SingleThreadFact]
    public Task ALargeUnsentFileAlone_IsWrittenWholeAtAClose_AndItsRowGoesWhenDiscarded()
        => this.LargeFileAsync(string.Empty);

    private async Task LargeFileAsync(string body)
    {
        Guid clientMessageId = Guid.CreateVersion7();
        PickedMediaFile file = new() { FileName = "lớn.pdf", ContentType = "application/pdf", Data = new byte[11 * 1024 * 1024] };
        KeptMessage whole = new(
            new OutgoingMessage(s_room, clientMessageId, body) { File = file },
            new ChatMessageItem
            {
                MessageId = clientMessageId,
                ClientMessageId = clientMessageId,
                RoomId = s_room,
                RoomSeq = 0,
                SenderId = Guid.CreateVersion7(),
                SenderName = "Tôi",
                CreatedAtUtc = _time.GetUtcNow(),
                Body = body,
                DeliveryState = MessageDeliveryState.NotConfirmed,
                IsKept = true,
            },
            1);
        List<KeptMessage> stored = body.Length == 0 ? [] : [whole with { Message = whole.Message with { File = null } }];
        bool isOnline = true;
        IWorkspaceSession full = Session("a", isOnline: () => isOnline);
        _ = full.LoadKeptMessagesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<KeptMessage>>([whole]));
        IWorkspaceSession next = Session("a", isOnline: () => isOnline);
        _ = next.LoadKeptMessagesAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<IReadOnlyList<KeptMessage>>([.. stored]));
        _ = next.SaveKeptMessageAsync(Arg.Any<KeptMessage>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            stored.Clear();
            stored.Add(call.Arg<KeptMessage>());
            return Task.CompletedTask;
        });
        _gateway.Restores(
            "a",
            () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, full)),
            () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, next)));
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.UntilAsync(() => shell.ActiveWorkspace?.Session == full).ConfigureAwait(true);

            isOnline = false;
            _time.Advance(AppShellViewModel.OfflineCloseAfter + TimeSpan.FromSeconds(1));
            await this.UntilAsync(() => shell.ActiveWorkspace?.Session == next).ConfigureAwait(true);

            _ = next.Received(1).SaveKeptMessageAsync(Arg.Is<KeptMessage>(k => k.Message.File!.Data.Length == file.Data.Length), Arg.Any<CancellationToken>());
            await shell.ActiveWorkspace!.SelectRoomAsync(s_room).ConfigureAwait(true);
            await this.UntilAsync(() => shell.ActiveWorkspace!.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Any()).ConfigureAwait(true);
            shell.ActiveWorkspace!.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single().RemoveUnsentCommand!.Execute(null);

            _ = next.Received(1).RemoveKeptMessageAsync(s_room, clientMessageId, Arg.Any<CancellationToken>());
        }
    }

    [SingleThreadFact]
    public async Task BackInFront_TheOpenAccountIsChecked_AndNoneOnTheWayOut()
    {
        IWorkspaceSession session = Session("a");
        _gateway.Restores("a", () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, session)));
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.UntilAsync(() => shell.ActiveWorkspace is not null).ConfigureAwait(true);

            shell.SetAppInFront(false);
            ((IConnectionCheckWorkspaceSession)session).DidNotReceive().CheckConnectionNow();
            shell.SetAppInFront(true);
            ((IConnectionCheckWorkspaceSession)session).Received(1).CheckConnectionNow();
        }
    }

    // The session's own waits bring a dropped link back; a look each second must not cut them short.
    [SingleThreadFact]
    public async Task ALinkThatIsDown_IsNotAskedByTheWatch()
    {
        bool isOnline = true;
        IWorkspaceSession session = Session("a", isOnline: () => isOnline);
        _ = ((IConnectionCheckWorkspaceSession)session).ConnectionProofs.Returns(1L);
        _gateway.Restores("a", () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, session)));
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.UntilAsync(() => shell.ActiveWorkspace is not null).ConfigureAwait(true);
            isOnline = false;

            for (int i = 0; i < 30; i++)
            {
                _time.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(10).ConfigureAwait(true);
            }

            ((IConnectionCheckWorkspaceSession)session).DidNotReceive().CheckConnectionNow();
        }
    }

    [SingleThreadFact]
    public async Task BackInFront_TheSessionAtTheGateAndTheOneWaitingBehindIt_AreChecked()
    {
        IWorkspaceSession first = Session("a", requiresPassword: true);
        IWorkspaceSession second = Session("b", requiresPassword: true);
        _gateway.Restores("a", () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, first)));
        _gateway.Restores("b", () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, second)));
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.UntilAsync(() => _gateway.Calls("b") == 1 && shell.RequiredPassword.IsBlocking).ConfigureAwait(true);

            shell.SetAppInFront(true);

            ((IConnectionCheckWorkspaceSession)first).Received(1).CheckConnectionNow();
            ((IConnectionCheckWorkspaceSession)second).Received(1).CheckConnectionNow();
        }
    }

    [SingleThreadFact]
    public async Task BackInFront_AnAccountUnderClosing_IsLeftAlone()
    {
        bool isOnline = true;
        IWorkspaceSession session = Session("a", isOnline: () => isOnline);
        TaskCompletionSource written = new();
        _ = session.SaveDraftAsync(Arg.Any<Guid>(), Arg.Any<RoomDraftState>(), Arg.Any<CancellationToken>()).Returns(written.Task);
        _gateway.Restores(
            "a",
            () => Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, session)),
            () => Task.FromResult(Fault("a")));
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.UntilAsync(() => shell.ActiveWorkspace is not null).ConfigureAwait(true);
            await shell.ActiveWorkspace!.SelectRoomAsync(s_room).ConfigureAwait(true);
            shell.ActiveWorkspace.MessageComposer.ComposerText = "bản nháp";

            // The return itself finds the fifteen minutes passed: the draft is still being written.
            shell.SetAppInFront(false);
            isOnline = false;
            _time.Advance(AppShellViewModel.OfflineCloseAfter);
            shell.SetAppInFront(true);

            Assert.True(shell.IsShowingClosedData);
            Assert.DoesNotContain(session.ReceivedCalls(), static c => c.GetMethodInfo().Name == "DisposeAsync");
            ((IConnectionCheckWorkspaceSession)session).DidNotReceive().CheckConnectionNow();
            written.SetResult();
        }
    }

    [SingleThreadFact]
    public async Task BackInFront_ThePauseBeforeTheNextRestoreEnds_AtMostOnceInFiveSeconds()
    {
        _gateway.Pause = TimeSpan.FromMinutes(5);
        _gateway.Restores("a", () => Task.FromResult(Fault("a")));
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            // The first ask is the start's own; the second goes before the first pause.
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await SettleAsync(() => shell.ClosedAccount is not null).ConfigureAwait(true);
            await Task.Delay(100).ConfigureAwait(true);
            int asked = _gateway.Calls("a");

            shell.SetAppInFront(true);
            await SettleAsync(() => _gateway.Calls("a") == asked + 1).ConfigureAwait(true);
            await Task.Delay(100).ConfigureAwait(true);

            shell.SetAppInFront(true);
            await Task.Delay(100).ConfigureAwait(true);
            Assert.Equal(asked + 1, _gateway.Calls("a"));

            _time.Advance(TimeSpan.FromSeconds(5));
            shell.SetAppInFront(true);
            await SettleAsync(() => _gateway.Calls("a") == asked + 2).ConfigureAwait(true);
        }
    }

    // Without moving the clock.
    private static async Task SettleAsync(Func<bool> condition)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The app did not get there.");
            await Task.Delay(10).ConfigureAwait(true);
        }
    }

    private static AccountRestore Fault(string scope) => new(AccountRestoreStatus.Fault, Account: Descriptor(scope));

    private static void AssertSignedOut(IWorkspaceSession session)
    {
        _ = ((ISessionConnectionWorkspaceSession)session).Received(1).ForgetTokenAsync(Arg.Any<CancellationToken>());
        _ = ((IPushRegistrationWorkspaceSession)session).Received(1).UnregisterPushAsync(Arg.Any<CancellationToken>());
        _ = ((ISessionConnectionWorkspaceSession)session).Received(1).SignOutAsync(Arg.Any<CancellationToken>());
    }

    private static ServerAccountDescriptor Descriptor(string scope)
        => new()
        {
            ScopeKey = "scope-" + scope,
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = ClosedDataHarness.ServerKey,
            },
            OrganizationId = ClosedDataHarness.Organization(scope),
            OrganizationName = scope,
            MemberId = Guid.CreateVersion7(),
            DisplayName = "Tôi",
        };

    // Open from the first ask, as a session of the real gateway is once the server answered.
    private static IWorkspaceSession Session(string scope, bool requiresPassword = false, Func<bool>? isOnline = null)
    {
        IWorkspaceSession session = (IWorkspaceSession)Substitute.For(
            [typeof(IWorkspaceSession), typeof(ILocalDataWorkspaceSession), typeof(ISessionConnectionWorkspaceSession), typeof(IPushRegistrationWorkspaceSession), typeof(IAccountWorkspaceSession), typeof(IConnectionCheckWorkspaceSession)],
            []);
        ILocalDataWorkspaceSession data = (ILocalDataWorkspaceSession)session;
        bool isOpen = false;
        _ = data.IsLocalDataOpen.Returns(_ => isOpen);
        _ = data.HasAuthenticatedConnection.Returns(_ => isOnline?.Invoke() ?? true);
        _ = data.OpenLocalDataAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            isOpen = true;
            return Task.FromResult(true);
        });
        _ = session.IsPasswordChangeRequired.Returns(requiresPassword);
        _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
        _ = session.Account.Returns(Descriptor(scope));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([Room()]));
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([Room()]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadKeptMessagesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<KeptMessage>>([]));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        return session;
    }

    private static ConversationRoomItem Room()
        => new() { RoomId = s_room, Section = WorkspaceSection.InternalChat, Kind = ConversationKind.PublicChannel, Title = "phòng" };

    private AppShellViewModel Shell()
        => FakeWorkspaceShell.Create(new SingleThreadUIDispatcher(), _time, startInWorkspace: false, connectionGateway: _gateway);

    // Each step of the clock also lets a pause before a retry end.
    private async Task UntilAsync(Func<bool> condition)
    {
        Stopwatch waited = Stopwatch.StartNew();
        do
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The app did not get there.");
            _time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(10).ConfigureAwait(true);
        }
        while (!condition());
    }

    private sealed class Gateway : IServerConnectionGateway, ISessionRestoreGateway
    {
        private readonly Dictionary<string, Queue<Func<Task<AccountRestore>>>> _restores = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _calls = new(StringComparer.Ordinal);

        public Queue<AccountRestore> Takes { get; } = new();

        public void Restores(string scope, params Func<Task<AccountRestore>>[] answers) => _restores["scope-" + scope] = new(answers);

        public int Calls(string scope) => _calls.GetValueOrDefault("scope-" + scope);

        public Task<IReadOnlyList<string>> ListStoredAccountsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>([.. _restores.Keys]);

        // The last answer repeats.
        public Task<AccountRestore> RestoreAccountAsync(string scopeKey, CancellationToken ct = default)
        {
            _calls[scopeKey] = _calls.GetValueOrDefault(scopeKey) + 1;
            Queue<Func<Task<AccountRestore>>> answers = _restores[scopeKey];
            return (answers.Count > 1 ? answers.Dequeue() : answers.Peek())();
        }

        public Task<AccountRestore> TakeStoredAccountAsync(string scopeKey, CancellationToken ct = default)
            => Task.FromResult(this.Takes.TryDequeue(out AccountRestore? taken) ? taken : new AccountRestore(AccountRestoreStatus.NoStoredSignIn));

        public TimeSpan Pause { get; set; } = TimeSpan.FromSeconds(1);

        public TimeSpan PauseBeforeRetry(int attempt) => this.Pause;

        public Task<IWorkspaceSession?> RestoreSessionAsync(Guid organizationId, CancellationToken ct = default)
            => Task.FromResult<IWorkspaceSession?>(null);

        public Task<ServerConnectionOutcome> ProbeServerAsync(string rawServerInput, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<PinnedServerEndpoint> TrustAndPinHostAsync(PinnedServerEndpoint pendingServer, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<PasswordSignInOutcome> SignInWithPasswordAsync(PinnedServerEndpoint server, string organizationSlug, string email, string password, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
