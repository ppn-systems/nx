// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Tests.Fixtures;

public sealed partial class FakeWorkspaceSession
{
    /// <inheritdoc />
    public void CloseOverseeRooms()
    {
        // The seeded rooms stand for the server's: a listing opened again reads them again.
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, bool HasMore, IReadOnlyList<ConversationRoomItem> Rooms)> ListOverseeRoomsAsync(
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default)
    {
        _ = ct;
        IReadOnlyList<ConversationRoomItem> rooms = [.. _rooms.Values.Where(static r => r.IsOverseeReadOnly).Take(limit <= 0 ? 50 : limit)];
        return Task.FromResult((OpStatus.Ok, false, rooms));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, bool HasMore, IReadOnlyList<ChatMessageItem> Messages)> ReadOverseeRoomHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default)
    {
        _ = ct;
        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room) || !room.IsOverseeReadOnly)
        {
            return Task.FromResult((OpStatus.NotFound, false, (IReadOnlyList<ChatMessageItem>)[]));
        }

        IReadOnlyList<ChatMessageItem> messages = _messages.TryGetValue(roomId, out List<ChatMessageItem>? list)
            ? [.. list.Where(m => beforeRoomSeq <= 0 || m.RoomSeq < beforeRoomSeq).OrderBy(static m => m.RoomSeq).TakeLast(limit <= 0 ? 50 : limit)]
            : [];
        return Task.FromResult((OpStatus.Ok, false, messages));
    }

    /// <summary>Grants or revokes the oversee permission on the showcase account.</summary>
    public void SetOverseePermission(bool granted)
    {
        HashSet<string> nodes = ["chat.channel.join_public", "chat.channel.create_public", "chat.room.manage_members"];
        if (granted)
        {
            _ = nodes.Add("compliance.oversee.read");
        }

        this.Account = this.Account with { EffectivePermissions = nodes };
    }
}
