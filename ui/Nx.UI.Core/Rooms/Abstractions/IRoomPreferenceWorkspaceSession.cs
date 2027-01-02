// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Rooms.Abstractions;

/// <summary>
/// Segregated workspace session port for the notification level, read state,
/// history clearing and leaving of the member's rooms. Pin, mute and hide are the session's, which decides by the kind of room.
/// </summary>
public interface IRoomPreferenceWorkspaceSession
{
    /// <summary>
    /// Raised with freshly synchronized internal rooms when the caller joined a room or a room or one of the caller's
    /// preferences changed.
    /// </summary>
    event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged;

    /// <summary>
    /// Raised when the caller is no longer in a room, because it was left or deleted; the flag is true when this
    /// device asked for that.
    /// </summary>
    event Action<Guid, bool>? RoomRemoved;

    /// <summary>Raised when the room list or read state changes from another device.</summary>
    event Action<Guid, long, int>? RoomReadStateUpdated;

    /// <summary>Leaves a non-managed group or channel.</summary>
    Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Updates the caller's notification level for a conversation.</summary>
    Task<OpStatus> SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default);

    /// <summary>Clears the caller's visible conversation history up to <paramref name="upToRoomSeq"/>.</summary>
    Task<OpStatus> ClearRoomHistoryAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default);

    /// <summary>
    /// Clears the history of the room for every member up to <paramref name="upToRoomSeq"/>. It cannot be undone; the server
    /// decides who may.
    /// </summary>
    Task<OpStatus> ClearRoomHistoryForEveryoneAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default);
}
