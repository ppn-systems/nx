// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Tests.Fixtures;

internal static class LocalStoreSeed
{
    /// <summary>
    /// Moves the room cursor to at least <paramref name="modSeq"/> the way a sync page does. The row that carries the
    /// value has long expired, so no load shows it.
    /// </summary>
    public static Task SeedCursorAsync(this ILocalWorkspaceStore store, Guid room, long modSeq)
        => store.ApplyRoomSyncAsync(
            room,
            [new StoredMessage(new ChatMessageItem { MessageId = Guid.NewGuid(), RoomId = room, RoomSeq = 0, SenderId = Guid.NewGuid(), SenderName = "seed", Body = "seed", CreatedAtUtc = DateTimeOffset.UnixEpoch }, modSeq, 1)],
            replaceRoomMessages: false);
}
