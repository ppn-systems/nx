// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Contacts;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Contacts;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>A contacts read that was not answered says nothing: what the last one said, or the store kept, stands.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The in-memory store holds no unmanaged resources.")]
public sealed class UnansweredContactsTests
{
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-0000000000b0");
    private static readonly Guid s_stranger = Guid.Parse("01930000-0000-7000-8000-0000000000bf");
    private static readonly Guid s_strangerRoom = Guid.Parse("01930000-0000-7000-8000-0000000000cf");

    private static readonly Guid[] s_friends =
        [.. Enumerable.Range(1, 6).Select(static i => Guid.Parse($"01930000-0000-7000-8000-0000000000b{i}"))];

    private readonly IContactSocketClient _socket = Substitute.For<IContactSocketClient>();
    private readonly InMemoryLocalWorkspaceStore _store = new("0123456789abcdef");

    [Fact]
    public async Task ARefusedRead_LeavesFriendsBadgeAndMainList_AlsoAfterARestartFromTheStore()
    {
        await this.StoreRoomsFromServerAsync().ConfigureAwait(true);
        this.ServerAnswers(OpStatus.Ok);
        WorkspaceViewModel first = this.Workspace();
        await using (first.ConfigureAwait(true))
        {
            await first.InitializeAsync().ConfigureAwait(true);
            List<Guid> main = Listed(first);
            Assert.Equal(6, main.Count);
            Assert.DoesNotContain(s_strangerRoom, main);

            this.ServerAnswers(OpStatus.Unavailable);
            await first.Contacts.RefreshAsync().ConfigureAwait(true);

            Assert.Equal(6, first.Contacts.Friends.TotalFriendsCount);
            Assert.Equal(1, first.PendingContactsBadgeCount);
            Assert.Equal(main, Listed(first));
        }

        // The server's rooms carry no stranger flag; storing them again keeps the one the store has.
        await this.StoreRoomsFromServerAsync().ConfigureAwait(true);
        WorkspaceViewModel restarted = this.Workspace();
        await using ConfiguredAsyncDisposable scope = restarted.ConfigureAwait(true);
        await restarted.InitializeAsync().ConfigureAwait(true);

        Assert.Equal(6, Listed(restarted).Count);
        Assert.DoesNotContain(s_strangerRoom, Listed(restarted));
        await restarted.SelectRoomAsync(s_strangerRoom).ConfigureAwait(true);
        Assert.True(restarted.Room.Relationship.ShowStrangerBanner);
    }

    [Fact]
    public async Task WhileTheReadIsHeld_AChatShowsNoBanner_AndTheAnswerDecides()
    {
        await this.StoreRoomsFromServerAsync().ConfigureAwait(true);
        TaskCompletionSource<SyncContactsOutcome> held = new();
        _ = _socket.SyncContactsAsync(Arg.Any<CancellationToken>()).Returns(held.Task);
        WorkspaceViewModel vm = this.Workspace();
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Task load = vm.InitializeAsync();
        await vm.SelectRoomAsync(s_strangerRoom).ConfigureAwait(true);
        Assert.False(vm.Room.Relationship.ShowStrangerBanner);

        held.SetResult(Outcome(OpStatus.Ok));
        await load.ConfigureAwait(true);
        Assert.True(vm.Room.Relationship.ShowStrangerBanner);
        Assert.True(vm.Room.Relationship.IsActivePeerUnconnected);
    }

    [Fact]
    public async Task AnAnsweredEmptyRead_EmptiesTheList()
    {
        await this.StoreRoomsFromServerAsync().ConfigureAwait(true);
        this.ServerAnswers(OpStatus.Ok);
        WorkspaceViewModel vm = this.Workspace();
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.InitializeAsync().ConfigureAwait(true);

        _ = _socket.SyncContactsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SyncContactsOutcome(OpStatus.Ok, true, [], [], [], [])));
        await vm.Contacts.RefreshAsync().ConfigureAwait(true);

        Assert.Equal(0, vm.Contacts.Friends.TotalFriendsCount);
        Assert.Empty(Listed(vm));
        Assert.All(await _store.LoadRoomsAsync().ConfigureAwait(true), static room => Assert.True(room.IsStranger));
    }

    [Fact]
    public async Task AReadThatEndsAfterTheSessionClosed_WritesNothing()
    {
        await this.StoreRoomsFromServerAsync().ConfigureAwait(true);
        this.ServerAnswers(OpStatus.Ok);
        FakeWorkspaceSessionState state = new() { IsDisposed = true };
        ContactSessionService contacts = new(_socket, _store, state);

        ContactsSnapshot read = await contacts.LoadContactsAsync().ConfigureAwait(true);

        Assert.Equal(6, read.Friends.Count);
        Assert.All(await _store.LoadRoomsAsync().ConfigureAwait(true), static room => Assert.False(room.IsStranger));
    }

    [Fact]
    public async Task AStoreThatCannotWrite_DoesNotFailTheRead()
    {
        this.ServerAnswers(OpStatus.Ok);
        ILocalWorkspaceStore broken = Substitute.For<ILocalWorkspaceStore>();
        _ = broken.SetStrangerFlagsAsync(Arg.Any<IReadOnlySet<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("disk full")));
        ContactSessionService contacts = new(_socket, broken);

        ContactsSnapshot read = await contacts.LoadContactsAsync().ConfigureAwait(true);

        Assert.True(read.IsAnswered);
        Assert.Equal(6, read.Friends.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWriteFromTheServer_KeepsTheStoredFlag_AndOnlyTheFlagWriteChangesIt(bool database)
    {
        string folder = Directory.CreateTempSubdirectory("nx-stranger-").FullName;
        ILocalWorkspaceStore store = database
            ? await SqliteLocalWorkspaceStore.OpenAsync("0123456789abcdef", Path.Combine(folder, "workspace.db")).ConfigureAwait(true)
            : _store;
        try
        {
            await store.UpsertRoomAsync(Direct(s_strangerRoom, s_stranger) with { IsStranger = true }).ConfigureAwait(true);

            using (IRoomListReplacement replacement = store.BeginRoomListReplacement())
            {
                await replacement.ReplaceAsync([Direct(s_strangerRoom, s_stranger)]).ConfigureAwait(true);
            }

            Assert.True(Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).IsStranger);

            // As the push of a hidden history writes it: the server's room, which says nothing of strangers.
            await store.UpsertRoomAsync(Direct(s_strangerRoom, s_stranger)).ConfigureAwait(true);
            Assert.True(Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).IsStranger);

            await store.SetStrangerFlagsAsync(new HashSet<Guid> { s_stranger }).ConfigureAwait(true);
            Assert.False(Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).IsStranger);

            await store.SetStrangerFlagsAsync(new HashSet<Guid>()).ConfigureAwait(true);
            Assert.True(Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).IsStranger);
        }
        finally
        {
            if (store is SqliteLocalWorkspaceStore sqlite)
            {
                await sqlite.DisposeAsync().ConfigureAwait(true);
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    // The path of the app: the contacts read writes to the database, which is closed and opened again between the reads.
    [Fact]
    public async Task AContactsRead_WritesTheFlagToTheDatabase_BothWays()
    {
        string folder = Directory.CreateTempSubdirectory("nx-stranger-").FullName;
        string path = Path.Combine(folder, "workspace.db");
        try
        {
            Guid friendRoom = Guid.Parse("01930000-0000-7000-8000-0000000000c1");
            await InDatabaseAsync(path, async store =>
            {
                await store.UpsertRoomAsync(Direct(friendRoom, s_friends[0])).ConfigureAwait(true);
                await store.UpsertRoomAsync(Direct(s_strangerRoom, s_stranger)).ConfigureAwait(true);
                this.ServerAnswers(OpStatus.Ok);
                _ = await new ContactSessionService(_socket, store).LoadContactsAsync().ConfigureAwait(true);
            }).ConfigureAwait(true);

            await InDatabaseAsync(path, async store =>
            {
                Assert.Equal([s_strangerRoom], await StrangersAsync(store).ConfigureAwait(true));
                using IRoomListReplacement replacement = store.BeginRoomListReplacement();
                await replacement.ReplaceAsync([Direct(friendRoom, s_friends[0]), Direct(s_strangerRoom, s_stranger)]).ConfigureAwait(true);
            }).ConfigureAwait(true);

            await InDatabaseAsync(path, async store =>
            {
                Assert.Equal([s_strangerRoom], await StrangersAsync(store).ConfigureAwait(true));

                // Now a friend: the next answered read takes the flag away.
                _ = _socket.SyncContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SyncContactsOutcome(
                    OpStatus.Ok, true, [new FriendContactSnapshot(s_stranger, "Bạn", "ban@example.test", Guid.Empty)], [], [], [])));
                _ = await new ContactSessionService(_socket, store).LoadContactsAsync().ConfigureAwait(true);
            }).ConfigureAwait(true);

            await InDatabaseAsync(path, async store => Assert.Equal([friendRoom], await StrangersAsync(store).ConfigureAwait(true)))
                .ConfigureAwait(true);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task InDatabaseAsync(string path, Func<SqliteLocalWorkspaceStore, Task> body)
    {
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync("0123456789abcdef", path).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await body(store).ConfigureAwait(true);
        }
    }

    private static async Task<List<Guid>> StrangersAsync(SqliteLocalWorkspaceStore store)
        => [.. (await store.LoadRoomsAsync().ConfigureAwait(true)).Where(static r => r.IsStranger).Select(static r => r.RoomId)];

    private static ConversationRoomItem Direct(Guid roomId, Guid peer) => new()
    {
        RoomId = roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.Direct,
        PeerMemberId = peer,
        Title = "Đồng nghiệp",
    };

    private static List<Guid> Listed(WorkspaceViewModel vm)
        => [.. vm.ConversationList.Conversations.Select(static r => r.RoomId).Order()];

    private static SyncContactsOutcome Outcome(OpStatus status)
        => status == OpStatus.Ok
            ? new SyncContactsOutcome(
                status,
                true,
                [.. s_friends.Select(static id => new FriendContactSnapshot(id, "Bạn", "ban@example.test", Guid.Empty))],
                [new FriendRequestSnapshot(Guid.CreateVersion7(), Guid.CreateVersion7(), "Người gửi", "gui@example.test", Guid.Empty, "chào", "search", 0)],
                [],
                [])
            : new SyncContactsOutcome(status, false, [], [], [], []);

    private static List<ConversationRoomItem> ServerRooms()
        => [.. s_friends.Select(static (peer, i) => Direct(Guid.Parse($"01930000-0000-7000-8000-0000000000c{i + 1}"), peer)), Direct(s_strangerRoom, s_stranger)];

    private void ServerAnswers(OpStatus status)
        => _ = _socket.SyncContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(Outcome(status)));

    private async Task StoreRoomsFromServerAsync()
    {
        using IRoomListReplacement replacement = _store.BeginRoomListReplacement();
        await replacement.ReplaceAsync(ServerRooms()).ConfigureAwait(true);
    }

    // The contacts service of the app over its store; the rest of the session is a double.
    private WorkspaceViewModel Workspace()
    {
        ContactSessionService contacts = new(_socket, _store);
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        _ = session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            MemberId = s_me,
            DisplayName = "Tôi",
        });
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => _store.LoadRoomsAsync());
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(ServerRooms()));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(call => contacts.LoadContactsAsync(call.Arg<CancellationToken>()));
        return new WorkspaceViewModel(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), Substitute.For<IFilePickerService>());
    }
}
