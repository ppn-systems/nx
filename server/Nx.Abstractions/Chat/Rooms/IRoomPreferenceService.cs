// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Rooms;

/// <summary>
/// Segregated application service managing per-member room preferences, history clearing, pinning, search, and mutual groups.
/// </summary>
public interface IRoomPreferenceService
{
    /// <summary>Updates the caller's personal pin, mute, and hide state for a room.</summary>
    Task<OpStatus> SetRoomPreferenceAsync(
        RequestContext context,
        RoomId roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default);

    /// <summary>Updates the caller's personal notification level for a room.</summary>
    Task<OpStatus> SetRoomNotifyLevelAsync(
        RequestContext context,
        RoomId roomId,
        NotifyLevel level,
        CancellationToken ct = default);

    /// <summary>Clears the caller's visible room history up to <paramref name="upToRoomSeq"/>.</summary>
    Task<OpStatus> ClearRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>Hides one message for the caller only.</summary>
    Task<OpStatus> HideMessageForMeAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        CancellationToken ct = default);

    /// <summary>Pins or unpins a message in a room.</summary>
    Task<OpStatus> SetMessagePinnedAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        bool isPinned,
        CancellationToken ct = default);

    /// <summary>
    /// Searches messages inside a room with optional sender and date filters. An empty <paramref name="roomId"/>
    /// searches every room the caller belongs to. <paramref name="before"/> is a newest-first keyset cursor.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<MessageRecord> Messages)> SearchRoomMessagesAsync(
        RequestContext context,
        RoomId roomId,
        string query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        SearchCursor? before = null,
        CancellationToken ct = default);

    /// <summary>Lists mutual groups shared with <paramref name="peerMemberId"/>.</summary>
    Task<(OpStatus Status, IReadOnlyList<RoomSummaryRecord> Rooms)> ListMutualGroupsAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default);
}
