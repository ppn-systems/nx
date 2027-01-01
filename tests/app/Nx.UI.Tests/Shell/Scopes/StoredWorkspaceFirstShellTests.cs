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
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Shell.Notifications;
using Xunit;

namespace Nx.UI.Tests.Shell.Scopes;

/// <summary>
/// The workspace stands as soon as the stored rooms are read; the server's lists follow behind it. With nothing stored it
/// waits for them.
/// </summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class StoredWorkspaceFirstShellTests
{
    private const string Scope = "0123456789abcdef";

    private static readonly Guid s_organization = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private static readonly Guid s_first = Guid.Parse("01930000-0000-7000-8000-0000000000c1");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-0000000000c2");
    private static readonly Guid s_new = Guid.Parse("01930000-0000-7000-8000-0000000000c3");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task StoredRooms_AreShown_WhileEveryServerListIsHeld()
    {
        Account account = new(Scope, stored: true);
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            Task attach = shell.AttachSessionAsync(account.Session);

            Assert.True(attach.IsCompletedSuccessfully);
            Assert.True(shell.IsShowingWorkspace);
            Assert.Equal([s_first, s_second], Listed(shell));

            account.Answer(s_first, s_second, s_new);
            Assert.Equal([s_first, s_second, s_new], Listed(shell));
        }
    }

    [Fact]
    public async Task WithNothingStored_TheWorkspaceWaitsForTheServer()
    {
        Account account = new(Scope, stored: false);
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            Task attach = shell.AttachSessionAsync(account.Session);

            Assert.False(attach.IsCompleted);
            Assert.Null(shell.ActiveWorkspace);

            account.Answer(s_first);
            await attach.ConfigureAwait(true);
            Assert.Equal([s_first], Listed(shell));
        }
    }

    [Fact]
    public async Task WithNothingStored_AFailedLoad_RemovesTheScope_AndIsReported()
    {
        Account account = new(Scope, stored: false);
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            Task attach = shell.AttachSessionAsync(account.Session);
            account.Rooms.SetException(new TimeoutException());

            _ = await Assert.ThrowsAsync<TimeoutException>(() => attach).ConfigureAwait(true);
            Assert.Null(shell.ActiveWorkspace);
            Assert.Empty(shell.Servers);
        }
    }

    // A cancellation is not swallowed by the loader: behind a shown workspace it must neither end the scope nor be thrown.
    [Fact]
    public async Task ACancelledServerPart_LeavesTheStoredWorkspace()
    {
        Account account = new(Scope, stored: true);
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachStoredAsync(shell, account).ConfigureAwait(true);
            account.Rooms.SetCanceled();

            Assert.True(shell.IsShowingWorkspace);
            Assert.Equal([s_first, s_second], Listed(shell));
            await account.Session.DidNotReceive().DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ARoomTheMemberOpensDuringTheLoad_StaysOpen()
    {
        Account account = new(Scope, stored: true);
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachStoredAsync(shell, account).ConfigureAwait(true);
            await shell.ActiveWorkspace!.SelectRoomAsync(s_second).ConfigureAwait(true);

            account.Answer(s_first, s_second);

            Assert.Equal(s_second, shell.ActiveWorkspace.Room.ActiveRoomId);
        }
    }

    [Fact]
    public async Task ATappedNotification_OpensAStoredRoomAtOnce()
    {
        Account account = new(Scope, stored: true);
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachStoredAsync(shell, account).ConfigureAwait(true);

            await shell.OpenPushTargetAsync(new RoomPushTarget(s_organization, s_second)).ConfigureAwait(true);

            Assert.Equal(s_second, shell.ActiveWorkspace!.Room.ActiveRoomId);
        }
    }

    [Fact]
    public async Task ATappedNotification_ForARoomTheStoreLacks_WaitsForTheServersList()
    {
        Account account = new(Scope, stored: true);
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachStoredAsync(shell, account).ConfigureAwait(true);
            Guid open = shell.ActiveWorkspace!.Room.ActiveRoomId;

            await shell.OpenPushTargetAsync(new RoomPushTarget(s_organization, s_new)).ConfigureAwait(true);
            Assert.Equal(open, shell.ActiveWorkspace.Room.ActiveRoomId);

            account.Answer(s_first, s_second, s_new);
            Assert.Equal(s_new, shell.ActiveWorkspace.Room.ActiveRoomId);
        }
    }

    [Fact]
    public async Task ASignOutDuringTheLoad_LeavesTheSignInScreen_WhateverTheListsSayLater()
    {
        Account account = new(Scope, stored: true);
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachStoredAsync(shell, account).ConfigureAwait(true);
            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

            account.Answer(s_first, s_second);

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingChooseServer);
            await account.Session.Received(1).DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ASessionTheServerEndsDuringTheLoad_IsRemoved()
    {
        Account account = new(Scope, stored: true);
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachStoredAsync(shell, account).ConfigureAwait(true);
            ((ISessionConnectionWorkspaceSession)account.Session).SessionEnded += Raise.Event<Action>();

            account.Rooms.SetException(new ObjectDisposedException("session"));

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.ChooseServer.HasError);
        }
    }

    [Fact]
    public async Task AnAttachThatOvertakesTheLoad_TakesTheScreen_AndTheOlderOneStaysGone()
    {
        Account older = new(Scope, stored: true);
        Account newer = new(Scope, stored: true);
        AppShellViewModel shell = this.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachStoredAsync(shell, older).ConfigureAwait(true);
            await AttachStoredAsync(shell, newer).ConfigureAwait(true);

            older.Answer(s_new);

            Assert.Same(newer.Session, shell.ActiveWorkspace!.Session);
            Assert.Equal([s_first, s_second], Listed(shell));
            await older.Session.Received(1).DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ASessionDisposedWhileTheServerPartRuns_IsLeftToWhoeverDisposedIt()
    {
        Account account = new(Scope, stored: true);
        AppShellViewModel shell = this.Shell();
        await AttachStoredAsync(shell, account).ConfigureAwait(true);
        await shell.DisposeAsync().ConfigureAwait(true);

        account.Rooms.SetException(new ObjectDisposedException("session"));

        await account.Session.Received(1).DisposeAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task AnAccountThatComesBackByItself_IsLockedBeforeItIsShown()
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> store = new();
        Account account = new(Scope, stored: true, localData: true);
        _ = account.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(store.Task);
        AppShellViewModel shell = this.Shell(Gateway(account));
        await using (shell.ConfigureAwait(true))
        {
            shell.Settings.LockOnIdle = true;

            Task restore = shell.RestoreLastSessionAsync();
            await UntilAsync(() => account.Session.ReceivedCalls().Any(static c => c.GetMethodInfo().Name == "LoadCachedRoomsAsync")).ConfigureAwait(true);
            // Past the idle time of the lock, short of the time without a connection that closes the data.
            _time.Advance(TimeSpan.FromMinutes(6));
            store.SetResult([Room(s_first), Room(s_second)]);
            await restore.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            // The lists are still held: the workspace is there, and already locked.
            Assert.False(account.Rooms.Task.IsCompleted);
            Assert.NotNull(shell.ActiveWorkspace);
            Assert.True(shell.IsWorkspaceLocked);
            account.Answer(s_first);
        }
    }

    // The second account of a start never has the screen: it joins the rail and its lists are read there.
    [Fact]
    public async Task AnAccountWithoutTheScreen_ReadsItsListsOnTheRail()
    {
        Account shown = new(Scope, stored: true);
        Account quiet = new("fedcba9876543210", stored: true);
        AppShellViewModel shell = this.Shell(Gateway(shown, quiet));
        await using (shell.ConfigureAwait(true))
        {
            shown.Answer(s_first);
            await shell.RestoreLastSessionAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.Same(shown.Session, shell.ActiveWorkspace!.Session);
            _ = quiet.Session.Received(1).LoadRoomsAsync(Arg.Any<CancellationToken>());
            quiet.Answer(s_new);

            shell.Servers.Single(static item => item.ScopeKey == "fedcba9876543210").SelectCommand.Execute(null);
            Assert.Equal([s_new], Listed(shell));
        }
    }

    // Fails rather than waits when the attach needs the server's lists.
    private static Task AttachStoredAsync(AppShellViewModel shell, Account account)
    {
        Task attach = shell.AttachSessionAsync(account.Session);
        Assert.True(attach.IsCompletedSuccessfully, "The workspace waited for the server.");
        return attach;
    }

    private static List<Guid> Listed(AppShellViewModel shell)
        => [.. shell.ActiveWorkspace!.ConversationList.Conversations.Select(static r => r.RoomId).Order()];

    private static ConversationRoomItem Room(Guid roomId) => new()
    {
        RoomId = roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = "Phòng",
    };

    private static async Task UntilAsync(Func<bool> condition)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), "The app did not get there.");
            await Task.Delay(5).ConfigureAwait(true);
        }
    }

    private static IServerConnectionGateway Gateway(params Account[] accounts)
    {
        IServerConnectionGateway gateway = Substitute.For<IServerConnectionGateway, ISessionRestoreGateway>();
        ISessionRestoreGateway restore = (ISessionRestoreGateway)gateway;
        List<string> scopeKeys = [.. accounts.Select(static a => a.Session.Account.ScopeKey)];
        _ = restore.ListStoredAccountsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>(scopeKeys));
        foreach (Account account in accounts)
        {
            string scopeKey = account.Session.Account.ScopeKey;
            _ = restore.RestoreAccountAsync(scopeKey, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new AccountRestore(AccountRestoreStatus.Restored, account.Session)));
        }

        return gateway;
    }

    private AppShellViewModel Shell(IServerConnectionGateway? gateway = null)
        => FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false, connectionGateway: gateway, localization: new LocalizationService());

    /// <summary>A session whose room list the test answers; with <c>stored</c> the device already holds two rooms.</summary>
    private sealed class Account
    {
        public Account(string scopeKey, bool stored, bool localData = false)
        {
            IWorkspaceSession session = localData
                ? Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession, ILocalDataWorkspaceSession>()
                : Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
            this.Session = session;
            if (localData)
            {
                _ = ((ILocalDataWorkspaceSession)session).IsLocalDataOpen.Returns(true);
                _ = ((ILocalDataWorkspaceSession)session).HasAuthenticatedConnection.Returns(true);
            }

            _ = session.Account.Returns(new ServerAccountDescriptor
            {
                ScopeKey = scopeKey,
                Server = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                },
                OrganizationId = s_organization,
                OrganizationName = "Organization",
                MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
                DisplayName = "Tôi",
            });
            _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
            _ = ((ISessionConnectionWorkspaceSession)session).SignOutAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(stored ? [Room(s_first), Room(s_second)] : []));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(this.Rooms.Task);
            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot()));
        }

        public IWorkspaceSession Session { get; }

        // Without a continuation of its own a test sees everything the answer leads to when this returns.
        public TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> Rooms { get; } = new();

        public void Answer(params Guid[] rooms) => this.Rooms.SetResult([.. rooms.Select(Room)]);
    }
}
