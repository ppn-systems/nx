// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

[Collection("Headless")]
public sealed class LocalStoreRoomRemovalTests : IDisposable
{
    private const string ScopeKey = "0123456789abcdef";

    private readonly TempFolder _temp = new("nx-ws-");

    private string DbPath => Path.Combine(_temp.Path, "scope", "store-1");

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovingARoom_LeavesNoRowForItInAnyTable_AndKeepsTheSavedFile(bool byRoomListReplace)
    {
        _ = Directory.CreateDirectory(_temp.Path);
        string savedFile = _temp.File("saved.txt");
        await File.WriteAllTextAsync(savedFile, "x").ConfigureAwait(true);
        Seeded seeded;
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            seeded = await SeedAsync(store, savedFile).ConfigureAwait(true);
            await RemoveAsync(store, seeded, byRoomListReplace).ConfigureAwait(true);
            await AssertPathsAsync(store, seeded).ConfigureAwait(true);

            List<string> keys = [seeded.Removed.ToString("D"), .. seeded.RemovedMessages.ConvertAll(static id => id.ToString("D"))];
            Assert.Equal([], await RowsMentioningAsync(store, keys).ConfigureAwait(true));
            Assert.NotEqual([], await RowsMentioningAsync(store, [seeded.Kept.ToString("D")]).ConfigureAwait(true));
        }

        Assert.True(File.Exists(savedFile));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InMemory_RemovingARoom_DropsItsSavedPaths(bool byRoomListReplace)
    {
        DiskLocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            Seeded seeded = await SeedAsync(store, "/tmp/saved").ConfigureAwait(true);
            await RemoveAsync(store, seeded, byRoomListReplace).ConfigureAwait(true);
            await AssertPathsAsync(store, seeded).ConfigureAwait(true);
        }
    }

    /// <summary>Two rooms; the removed one has a saved path on a cached message and one on a message a resync dropped.</summary>
    private static async Task<Seeded> SeedAsync(ILocalWorkspaceStore store, string savedPath)
    {
        ConversationRoomItem removed = Room();
        ConversationRoomItem kept = Room();
        await store.ReplaceRoomListAsync([removed, kept]).ConfigureAwait(true);
        List<Guid> removedMessages = [];
        Guid keptMessage = Guid.Empty;
        foreach (ConversationRoomItem room in new[] { removed, kept })
        {
            ChatMessageItem old = Message(room.RoomId, 1);
            ChatMessageItem current = Message(room.RoomId, 2);
            await store.UpsertMessagesAsync(room.RoomId, [new StoredMessage(old, 1)]).ConfigureAwait(true);
            await store.SetSavedAttachmentPathAsync(old.MessageId, savedPath).ConfigureAwait(true);
            await store.ApplyRoomSyncAsync(room.RoomId, [new StoredMessage(current, 2)], replaceRoomMessages: true, new RoomRemovals(0, [])).ConfigureAwait(true);
            await store.SetSavedAttachmentPathAsync(current.MessageId, savedPath).ConfigureAwait(true);

            // Saving the dropped message's file again must not lose the room it belongs to.
            await store.SetSavedAttachmentPathAsync(old.MessageId, savedPath).ConfigureAwait(true);
            await store.ReplaceMembersAsync(room.RoomId, [new ConversationMemberItem { MemberId = Guid.NewGuid(), DisplayName = "x" }]).ConfigureAwait(true);
            await store.SaveDraftAsync(room.RoomId, new RoomDraftState("d", null, ComposerMode.PublicReply)).ConfigureAwait(true);
            if (room.RoomId == removed.RoomId)
            {
                removedMessages.AddRange([old.MessageId, current.MessageId]);
            }
            else
            {
                keptMessage = current.MessageId;
            }
        }

        return new Seeded(removed.RoomId, kept, removedMessages, keptMessage);
    }

    private static Task RemoveAsync(ILocalWorkspaceStore store, Seeded seeded, bool byRoomListReplace)
        => byRoomListReplace ? store.ReplaceRoomListAsync([seeded.KeptRoom]) : store.RemoveRoomAsync(seeded.Removed);

    private static async Task AssertPathsAsync(ILocalWorkspaceStore store, Seeded seeded)
    {
        IReadOnlyDictionary<Guid, string> paths = await store.LoadSavedAttachmentPathsAsync().ConfigureAwait(true);
        Assert.Equal(2, paths.Count);
        Assert.True(paths.ContainsKey(seeded.KeptMessage));
        Assert.All(seeded.RemovedMessages, id => Assert.False(paths.ContainsKey(id)));
    }

    /// <summary>Every row of every table that has one of <paramref name="keys"/> as a column value.</summary>
    private static async Task<List<string>> RowsMentioningAsync(DiskLocalWorkspaceStore store, List<string> keys)
    {
        List<string> found = [];
        Find(await StoreProbe.RowsAsync<RoomRow>(store).ConfigureAwait(true), keys, found);
        Find(await StoreProbe.RowsAsync<MessageRow>(store).ConfigureAwait(true), keys, found);
        Find(await StoreProbe.RowsAsync<MemberListRow>(store).ConfigureAwait(true), keys, found);
        Find(await StoreProbe.RowsAsync<LabelRow>(store).ConfigureAwait(true), keys, found);
        Find(await StoreProbe.RowsAsync<DraftRow>(store).ConfigureAwait(true), keys, found);
        Find(await StoreProbe.RowsAsync<KeptRow>(store).ConfigureAwait(true), keys, found);
        Find(await StoreProbe.RowsAsync<SavedPathRow>(store).ConfigureAwait(true), keys, found);
        Find(await StoreProbe.RowsAsync<CursorRow>(store).ConfigureAwait(true), keys, found);
        Find(await StoreProbe.RowsAsync<MemberNameRow>(store).ConfigureAwait(true), keys, found);
        Find(await StoreProbe.RowsAsync<MarkRow>(store).ConfigureAwait(true), keys, found);
        return found;
    }

    private static void Find<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields)] TRow>(List<TRow> rows, List<string> keys, List<string> found)
    {
        foreach (TRow row in rows)
        {
            foreach (FieldInfo field in typeof(TRow).GetFields())
            {
                if (field.GetValue(row) is Guid value && keys.Contains(value.ToString("D")))
                {
                    found.Add(typeof(TRow).Name + "." + field.Name);
                }
            }
        }
    }

    private static ConversationRoomItem Room() => new()
    {
        RoomId = Guid.NewGuid(),
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = "r",
        LastActivityAtUtc = DateTimeOffset.UnixEpoch,
    };

    private static ChatMessageItem Message(Guid room, long seq)
        => new() { MessageId = Guid.NewGuid(), RoomId = room, RoomSeq = seq, SenderId = Guid.NewGuid(), SenderName = "An", Body = "hi", CreatedAtUtc = DateTimeOffset.UnixEpoch };

    private sealed record Seeded(Guid Removed, ConversationRoomItem KeptRoom, List<Guid> RemovedMessages, Guid KeptMessage)
    {
        public Guid Kept => this.KeptRoom.RoomId;
    }
}
