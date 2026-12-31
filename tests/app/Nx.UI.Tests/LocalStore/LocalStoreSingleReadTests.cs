// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

public sealed class LocalStoreSingleReadTests
{
    [Fact]
    public async Task LoadingTheRooms_ReadsEachStoredRoomOnce()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("nx-once-");
        try
        {
            SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore
                .OpenAsync("0123456789abcdef", Path.Combine(directory.FullName, "workspace.db")).ConfigureAwait(true);
            await using (store.ConfigureAwait(true))
            {
                for (int i = 0; i < 3; i++)
                {
                    await store.UpsertRoomAsync(new ConversationRoomItem { RoomId = Guid.CreateVersion7(), Title = "Room", Section = WorkspaceSection.InternalChat, Kind = ConversationKind.PrivateChannel }).ConfigureAwait(true);
                }

                // The table is put behind a view that counts each payload handed out, on the store's own connection.
                SqliteConnection connection = (SqliteConnection)typeof(SqliteLocalWorkspaceStore)
                    .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                    .Single(static field => field.FieldType == typeof(SqliteConnection))
                    .GetValue(store)!;
                int read = 0;
                connection.CreateFunction("counted", (string payload) =>
                {
                    read++;
                    return payload;
                });
                using (SqliteCommand command = connection.CreateCommand())
                {
                    command.CommandText = "ALTER TABLE rooms RENAME TO rooms_held; "
                        + "CREATE VIEW rooms AS SELECT room_id, sort_key, counted(payload) AS payload FROM rooms_held;";
                    _ = await command.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                IReadOnlyList<ConversationRoomItem> rooms = await store.LoadRoomsAsync().ConfigureAwait(true);

                Assert.Equal(3, rooms.Count);
                Assert.Equal(3, read);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
    }
}
