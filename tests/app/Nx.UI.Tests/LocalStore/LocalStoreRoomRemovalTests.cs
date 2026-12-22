// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

[Collection("Headless")]
public sealed class LocalStoreRoomRemovalTests : IDisposable
{
    private const string ScopeKey = "0123456789abcdef";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-ws-" + Guid.NewGuid().ToString("N"));

    private string DbPath => Path.Combine(this._dir, "scope", "workspace.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(this._dir))
            {
                Directory.Delete(this._dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovingARoom_LeavesNoRowForItInAnyTable_AndKeepsTheSavedFile(bool byRoomListReplace)
    {
        _ = Directory.CreateDirectory(this._dir);
        string savedFile = Path.Combine(this._dir, "saved.txt");
        await File.WriteAllTextAsync(savedFile, "x").ConfigureAwait(true);
        Seeded seeded;
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            seeded = await SeedAsync(store, savedFile).ConfigureAwait(true);
            await RemoveAsync(store, seeded, byRoomListReplace).ConfigureAwait(true);
            await AssertPathsAsync(store, seeded).ConfigureAwait(true);
        }

        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadOnly;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        List<string> keys = [seeded.Removed.ToString("D"), .. seeded.RemovedMessages.ConvertAll(static id => id.ToString("D"))];
        Assert.Equal([], RowsMentioning(raw, keys));
        Assert.NotEqual([], RowsMentioning(raw, [seeded.Kept.ToString("D")]));
        Assert.True(File.Exists(savedFile));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InMemory_RemovingARoom_DropsItsSavedPaths(bool byRoomListReplace)
    {
        InMemoryLocalWorkspaceStore store = new(ScopeKey);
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
        await store.ReplaceRoomsAsync([removed, kept]).ConfigureAwait(true);
        List<Guid> removedMessages = [];
        Guid keptMessage = Guid.Empty;
        foreach (ConversationRoomItem room in new[] { removed, kept })
        {
            ChatMessageItem old = Message(room.RoomId, 1);
            ChatMessageItem current = Message(room.RoomId, 2);
            await store.UpsertMessagesAsync(room.RoomId, [new StoredMessage(old, 1, 0)]).ConfigureAwait(true);
            await store.SetSavedAttachmentPathAsync(old.MessageId, savedPath).ConfigureAwait(true);
            await store.ApplyRoomSyncAsync(room.RoomId, [new StoredMessage(current, 2, 0)], replaceRoomMessages: true).ConfigureAwait(true);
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
        => byRoomListReplace ? store.ReplaceRoomsAsync([seeded.KeptRoom]) : store.RemoveRoomAsync(seeded.Removed);

    private static async Task AssertPathsAsync(ILocalWorkspaceStore store, Seeded seeded)
    {
        IReadOnlyDictionary<Guid, string> paths = await store.LoadSavedAttachmentPathsAsync().ConfigureAwait(true);
        Assert.Equal(2, paths.Count);
        Assert.True(paths.ContainsKey(seeded.KeptMessage));
        Assert.All(seeded.RemovedMessages, id => Assert.False(paths.ContainsKey(id)));
    }

    /// <summary>Every row of every table that has one of <paramref name="keys"/> as a column value.</summary>
    private static List<string> RowsMentioning(SqliteConnection connection, List<string> keys)
    {
        List<string> tables = [];
        using (SqliteCommand list = connection.CreateCommand())
        {
            list.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
            using SqliteDataReader reader = list.ExecuteReader();
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
            }
        }

        List<string> found = [];
        foreach (string table in tables)
        {
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM " + table;
            using SqliteDataReader reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    if (!reader.IsDBNull(i) && keys.Contains(reader.GetValue(i).ToString()!))
                    {
                        found.Add(table + "." + reader.GetName(i));
                    }
                }
            }
        }

        return found;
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
