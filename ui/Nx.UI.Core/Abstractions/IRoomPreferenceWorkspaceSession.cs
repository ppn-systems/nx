// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Segregated workspace session port for per-member conversation preferences, history clearing, and leaving rooms.
/// </summary>
public interface IRoomPreferenceWorkspaceSession
{
    /// <summary>Raised with freshly synchronized internal rooms when another device of the caller changed a room preference.</summary>
    event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged { add { } remove { } }

    /// <summary>Leaves a non-managed group or channel.</summary>
    Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Updates personal pin, mute, and hide state for a conversation.</summary>
    Task<OpStatus> SetRoomPreferenceAsync(
        Guid roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default);

    /// <summary>Updates the caller's notification level for a conversation.</summary>
    Task<OpStatus> SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default)
        => Task.FromResult(OpStatus.Forbidden);

    /// <summary>Clears the caller's visible conversation history up to <paramref name="upToRoomSeq"/>.</summary>
    Task<OpStatus> ClearRoomHistoryAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default);
}
