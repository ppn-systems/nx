// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Nalix.Database;
using Nalix.Database.Abstractions.Exceptions;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>What the store opened in memory promises beside what every store does.</summary>
public sealed class LocalStoreInMemoryTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e901");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000e902");
    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task NothingOfIt_ReachesADisk_AlsoPastTheMemoryBudgetOfTheMessages()
    {
        const long budget = 16L * 1024 * 1024;
        string scope = Guid.NewGuid().ToString("N")[..16];
        DiskLocalWorkspaceStore store = MemoryStore.Open(scope);
        await using (store.ConfigureAwait(true))
        {
            // 24 MB of text in four rooms, none with so many rows that a trim would take some.
            string body = new('x', 60_000);
            Guid[] rooms = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
            foreach (Guid room in rooms)
            {
                await store.UpsertMessagesAsync(
                    room,
                    [.. Enumerable.Range(1, 100).Select(seq => new StoredMessage(Message(room, Guid.NewGuid(), seq) with { Body = body }, seq))]).ConfigureAwait(true);
            }

            foreach (Guid room in rooms)
            {
                Assert.Equal(100, (await store.LoadMessagesAsync(room, 200).ConfigureAwait(true)).Count(m => m.Body == body));
            }

            await store.RemoveRoomAsync(rooms[0]).ConfigureAwait(true);
            await store.CheckpointWhenLeftAsync().ConfigureAwait(true);

            DatabaseDataSource engine = StoreProbe.Engine(store);
            Assert.True(engine.TieredResidentBytes > budget, "The rows did not pass the budget of the store on disk.");
            Assert.Equal(0, engine.EvictedPageCount);
            Assert.True(string.IsNullOrEmpty(engine.Options.DirectoryPath), engine.Options.DirectoryPath);
            Assert.False(engine.IsEncrypted);
            Assert.Equal(0, store.CheckpointCount);
            Assert.False(Directory.Exists(ClientStoragePaths.GetScopeDirectory(scope)));
        }
    }

    [Fact]
    public async Task EveryCall_HasRunWhenItReturns()
    {
        DiskLocalWorkspaceStore store = MemoryStore.Open();
        await using (store.ConfigureAwait(true))
        {
            ChatMessageItem message = Message(s_room, s_message, 1);
            StoredMessage[] rows = [new(message, 1)];
            ConversationRoomItem room = Room();
            using IRoomListReplacement replacement = store.BeginRoomListReplacement();
            List<Task> calls =
            [
                store.LoadRoomsAsync(),
                replacement.ReplaceAsync([room]),
                store.SetStrangerFlagsAsync(new HashSet<Guid>()),
                store.UpsertRoomAsync(room),
                store.LoadMessagesAsync(s_room, 10),
                store.GetHighestRoomSeqAsync(s_room),
                store.UpsertMessagesAsync(s_room, rows),
                store.UpdatePollAsync(s_room, s_message, new PollItem { Options = [], Counts = [] }),
                store.UpdateChannelPollAsync(s_room, s_message, new ChannelPollItem()),
                store.UpdateFriendInviteAsync(s_room, s_message, new ChannelFriendInviteItem(default, default, s_t0, null)),
                store.UpsertPushedMessageAsync(s_room, rows[0]),
                store.ApplyRoomSyncAsync(s_room, rows, replaceRoomMessages: true, new RoomRemovals(0, [])),
                store.GetRoomSeqsAsync(s_room),
                store.ApplyConversationSyncAsync(s_room, rows, 1, replaceRoomMessages: false),
                store.GetHighestModSeqAsync(s_room),
                store.LoadMembersAsync(s_room),
                store.ReplaceMembersAsync(s_room, []),
                store.LoadLabelsAsync(),
                store.ReplaceLabelsAsync([]),
                store.LoadMemberNamesAsync(),
                store.SaveMemberNamesAsync([]),
                store.LoadDraftsAsync(),
                store.SaveDraftAsync(s_room, null),
                store.LoadKeptMessagesAsync(),
                store.SaveKeptMessageAsync(new KeptMessage(new OutgoingMessage(s_room, s_message, "m"), message, 1)),
                store.RemoveKeptMessageAsync(s_room, s_message),
                store.LoadSavedAttachmentPathsAsync(),
                store.SetSavedAttachmentPathAsync(s_message, "tep-gia"),
                store.DeleteMessageAsync(s_room, s_message),
                store.ClearRoomMessagesAsync(s_room, 1),
                store.RemoveRoomAsync(s_room),
            ];

            Assert.All(calls, static call => Assert.True(call.IsCompletedSuccessfully, call.Status.ToString()));
        }
    }

    [Fact]
    public async Task AWriteThatFails_KeepsWhatIsHeld()
    {
        DiskLocalWorkspaceStore store = MemoryStore.Open();
        await using (store.ConfigureAwait(true))
        {
            RoomDraftState draft = new("đang gõ", null, ComposerMode.PublicReply);
            await store.SaveDraftAsync(s_room, draft).ConfigureAwait(true);

            _ = await Assert.ThrowsAsync<NullReferenceException>(() => store.UpsertMessagesAsync(s_room, [null!])).ConfigureAwait(true);

            Assert.Equal(draft, (await store.LoadDraftsAsync().ConfigureAwait(true))[s_room]);
        }
    }

    [Fact]
    public async Task DamageMetInMemory_LeavesNoMarkOnTheDisk()
    {
        DiskLocalWorkspaceStore store = MemoryStore.Open();
        await using (store.ConfigureAwait(true))
        {
            _ = await Assert.ThrowsAsync<DatabaseCorruptionException>(
                () => StoreProbe.QueuedAsync(store, static () => throw new DatabaseCorruptionException("hong"))).ConfigureAwait(true);

            // A store in memory has no folder, so a mark would land beside the working folder's files.
            Assert.False(File.Exists(StoreOpener.DamageMarkSuffix));
        }
    }

    [Fact]
    public async Task TwoStoresInMemory_ShareNothing()
    {
        DiskLocalWorkspaceStore one = MemoryStore.Open("0123456789abcdef");
        DiskLocalWorkspaceStore other = MemoryStore.Open("0123456789abcdef");
        await using (one.ConfigureAwait(true))
        await using (other.ConfigureAwait(true))
        {
            await one.UpsertRoomAsync(Room()).ConfigureAwait(true);
            await one.UpsertMessagesAsync(s_room, [new StoredMessage(Message(s_room, s_message, 1), 1)]).ConfigureAwait(true);
            await one.SaveDraftAsync(s_room, new RoomDraftState("d", null, ComposerMode.PublicReply)).ConfigureAwait(true);
            await one.SaveMemberNamesAsync([new MemberNameEntry(s_room, "An", false)]).ConfigureAwait(true);

            Assert.Empty(await other.LoadRoomsAsync().ConfigureAwait(true));
            Assert.Empty(await other.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));
            Assert.Empty(await other.LoadDraftsAsync().ConfigureAwait(true));
            Assert.Empty(await other.LoadMemberNamesAsync().ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Disposing_ClosesTheEngine_AndLetsTheStoreGo()
    {
        WeakReference held = await OpenUseAndDisposeAsync().ConfigureAwait(true);

        for (int i = 0; i < 10 && held.IsAlive; i++)
        {
            await Task.Delay(10).ConfigureAwait(true);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(held.IsAlive);
    }

    // A method of its own, so that nothing of the test's frame still holds the store.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> OpenUseAndDisposeAsync()
    {
        DiskLocalWorkspaceStore store = MemoryStore.Open();
        await store.UpsertRoomAsync(Room()).ConfigureAwait(false);
        DatabaseDataSource engine = StoreProbe.Engine(store);

        await store.DisposeAsync().ConfigureAwait(false);

        Assert.True(engine.IsDisposed);
        Assert.True(store.Closed.IsCompleted);
        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => store.LoadRoomsAsync()).ConfigureAwait(false);
        return new WeakReference(store);
    }

    private static ChatMessageItem Message(Guid room, Guid id, long seq)
        => new() { MessageId = id, RoomId = room, RoomSeq = seq, SenderId = s_room, SenderName = "An", Body = "m", CreatedAtUtc = s_t0 };

    private static ConversationRoomItem Room() => new()
    {
        RoomId = s_room,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = "kênh",
        LastActivityAtUtc = s_t0,
    };
}
