// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Storage.LocalStore;

/// <summary>
/// The rule that keeps a stored internal room from previewing a message that is gone or says something else now.
/// Both stores apply it wherever a room or a message is written or removed.
/// </summary>
internal sealed class StoredRoomPreview
{
    // Removed or cleared while this store was open: a room list asked for before that may still be written after it.
    private readonly HashSet<(Guid RoomId, long Seq)> _removed = [];
    private readonly Dictionary<Guid, long> _clearedUpTo = [];

    public void NoteRemoved(Guid roomId, long seq) => _ = _removed.Add((roomId, seq));

    public void NoteCleared(Guid roomId, long upToSeq)
        => _clearedUpTo[roomId] = Math.Max(upToSeq, _clearedUpTo.GetValueOrDefault(roomId));

    /// <summary>Whether <paramref name="room"/> previews a message at all that the rule can take back.</summary>
    public static bool Applies(ConversationRoomItem room)
        => room.Section == WorkspaceSection.InternalChat && room.LastMessagePreview.Length + room.LastMessageSenderPrefix.Length > 0;

    /// <summary><paramref name="room"/>, without its preview when it may no longer be shown.</summary>
    /// <param name="room">A room <see cref="Applies"/> to.</param>
    /// <param name="shown">The stored message at the room's <c>LastMessageSeq</c>, if one is held.</param>
    /// <param name="now">The clock expiry is measured by.</param>
    public ConversationRoomItem Sanitize(ConversationRoomItem room, ChatMessageItem? shown, DateTimeOffset now)
    {
        long seq = room.LastMessageSeq;
        bool withdrawn = (room.LastMessageExpiresAtUtc is { } end && end <= now)
            || (seq > 0 && (_removed.Contains((room.RoomId, seq)) || seq <= _clearedUpTo.GetValueOrDefault(room.RoomId)))
            || (shown is not null && (shown.IsRecalled || (shown.IsEdited && room.LastMessagePreview != RoomPreviewRules.Cut(shown.Body))))
            // A preview made before the file was removed may name it, or say what kind it was.
            || (shown is { RemovedFile: not RemovedFileKind.None } && !room.IsLastMessageFileRemoved
                && room.LastMessagePreview != RoomPreviewRules.Cut(shown.Body));
        return !withdrawn
            ? room
            : room with
            {
                LastMessageSenderId = Guid.Empty,
                LastMessageSenderPrefix = string.Empty,
                LastMessagePreview = string.Empty,
                LastMessageExpiresAtUtc = null,
            };
    }
}
