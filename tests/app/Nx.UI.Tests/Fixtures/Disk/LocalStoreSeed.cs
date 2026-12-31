// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.UI.Tests.Fixtures.Disk;

internal static class LocalStoreSeed
{
    /// <summary>
    /// Moves the room cursor to at least <paramref name="modSeq"/> the way a sync page does. The row that carries the
    /// value has long expired, so no load shows it.
    /// </summary>
    public static Task SeedCursorAsync(this ILocalWorkspaceStore store, Guid room, long modSeq)
        => store.ApplyRoomSyncAsync(
            room,
            [new StoredMessage(new ChatMessageItem { MessageId = Guid.NewGuid(), RoomId = room, RoomSeq = 0, SenderId = Guid.NewGuid(), SenderName = "seed", Body = "seed", CreatedAtUtc = DateTimeOffset.UnixEpoch }.EndingAt(1), modSeq)],
            replaceRoomMessages: false, new RoomRemovals(0, []));
}

internal static class StoredRows
{
    /// <summary>The message ending at <paramref name="unixMs"/>, or never when that is 0.</summary>
    public static ChatMessageItem EndingAt(this ChatMessageItem message, long unixMs)
        => message with { ExpiresAtUtc = unixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(unixMs) : null };

    /// <summary>Writes a room list with no other write between, as a load of the list does.</summary>
    public static async Task ReplaceRoomListAsync(this ILocalWorkspaceStore store, IReadOnlyList<ConversationRoomItem> rooms)
    {
        using IRoomListReplacement replacement = store.BeginRoomListReplacement();
        await replacement.ReplaceAsync(rooms).ConfigureAwait(false);
    }
}
