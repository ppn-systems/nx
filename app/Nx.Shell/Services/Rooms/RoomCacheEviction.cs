// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;

namespace Nx.Shell.Services.Rooms;

/// <summary>
/// Wraps the room-list push handler: every push is forwarded first, then a <see cref="RoomListChangeKind.Left"/> or
/// <see cref="RoomListChangeKind.RoomDeleted"/> push purges that room's local cache (messages, members, sync state, draft).
/// </summary>
internal sealed class RoomCacheEviction
{
    private readonly ILocalWorkspaceStore _store;
    private readonly Action<ChatRoomListPush> _inner;

    /// <summary>Creates the wrapper over the local store and the inner push handler.</summary>
    public RoomCacheEviction(ILocalWorkspaceStore store, Action<ChatRoomListPush> inner)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(inner);
        _store = store;
        _inner = inner;
    }

    /// <summary>Forwards the push, then purges the room's cache on Left/RoomDeleted; every other kind is only forwarded.</summary>
    public void OnPush(ChatRoomListPush push)
    {
        ArgumentNullException.ThrowIfNull(push);
        _inner(push);
        if (push.ChangeKind is RoomListChangeKind.Left or RoomListChangeKind.RoomDeleted)
        {
            _ = this.RemoveRoomAsync(push.RoomId);
        }
    }

    private async Task RemoveRoomAsync(Guid roomId)
    {
        try
        {
            await _store.RemoveRoomAsync(roomId).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Best effort: a failed purge must never surface from a push handler.
        catch (Exception)
#pragma warning restore CA1031
        {
            // Best effort: the next full room sync (`ReplaceRoomsAsync`) removes any room the server no longer lists.
        }
    }
}
