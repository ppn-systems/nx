// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Domain.Identifiers;

namespace Nx.Application.Chat;

/// <summary>
/// Application service implementing organization-isolated internal chat rooms, messages, sync, and read state.
/// </summary>
public interface IChatRoomService
{
    /// <summary>Binds an authenticated connection to all room timeline groups (<c>r:</c>) it belongs to.</summary>
    Task BindConnectionRoomsAsync(NxRequestContext context, CancellationToken ct = default);

    /// <summary>Opens or lazily creates a 1-1 direct message room with <paramref name="peerMemberId"/>.</summary>
    Task<OpenRoomResult> OpenDirectRoomAsync(
        NxRequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default);

    /// <summary>Creates a public or private channel inside the caller's organization.</summary>
    Task<OpenRoomResult> CreateChannelAsync(
        NxRequestContext context,
        CreateChannelCommand command,
        CancellationToken ct = default);

    /// <summary>Joins a public channel in the caller's organization.</summary>
    Task<ChatOperationStatus> JoinPublicChannelAsync(
        NxRequestContext context,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Adds one or more active organization members to a channel.</summary>
    Task<ChatOperationStatus> AddRoomMembersAsync(
        NxRequestContext context,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default);

    /// <summary>Removes the caller from a non-managed channel.</summary>
    Task<ChatOperationStatus> LeaveRoomAsync(
        NxRequestContext context,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Sends a message (or inline quote-reply) idempotently and fans out after commit.</summary>
    Task<SendMessageResult> SendMessageAsync(
        NxRequestContext context,
        SendMessageCommand command,
        CancellationToken ct = default);

    /// <summary>Advances the caller's monotonic read cursor in a room.</summary>
    Task<ChatOperationStatus> MarkRoomReadAsync(
        NxRequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>Joins room groups and returns authoritative room summaries for the caller.</summary>
    Task<SyncRoomsResult> SyncRoomsAsync(NxRequestContext context, CancellationToken ct = default);

    /// <summary>Returns state-based delta messages (<c>mod_seq &gt; sinceModSeq</c>) for a room.</summary>
    Task<SyncRoomResult> SyncRoomAsync(
        NxRequestContext context,
        RoomId roomId,
        long sinceModSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Returns an older keyset page of messages before <paramref name="beforeRoomSeq"/>.</summary>
    Task<GetRoomHistoryResult> GetRoomHistoryAsync(
        NxRequestContext context,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default);
}
