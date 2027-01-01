// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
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
            DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore
                .OpenAsync("0123456789abcdef", Path.Combine(directory.FullName, "store-1")).ConfigureAwait(true);
            await using (store.ConfigureAwait(true))
            {
                for (int i = 0; i < 3; i++)
                {
                    await store.UpsertRoomAsync(new ConversationRoomItem { RoomId = Guid.CreateVersion7(), Title = "Room", Section = WorkspaceSection.InternalChat, Kind = ConversationKind.PrivateChannel }).ConfigureAwait(true);
                }

                int read = 0;
                store.RoomDecoded = () => read++;

                IReadOnlyList<ConversationRoomItem> rooms = await store.LoadRoomsAsync().ConfigureAwait(true);

                Assert.Equal(3, rooms.Count);
                Assert.Equal(3, read);
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
