// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat;

/// <summary>
/// Application service implementing organization-isolated internal chat rooms, messages, sync, and read state.
/// </summary>
public interface IChatRoomService
{
    /// <summary>Binds an authenticated connection to all room timeline groups (<c>r:</c>) it belongs to.</summary>
    Task BindConnectionRoomsAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Opens or lazily creates a 1-1 direct message room with <paramref name="peerMemberId"/>.</summary>
    Task<OpenRoomResult> OpenDirectRoomAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default);

    /// <summary>Creates a public or private channel inside the caller's organization.</summary>
    Task<OpenRoomResult> CreateChannelAsync(
        RequestContext context,
        CreateChannelCommand command,
        CancellationToken ct = default);

    /// <summary>Joins a public channel in the caller's organization.</summary>
    Task<ChatOperationStatus> JoinPublicChannelAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Adds one or more active organization members to a channel.</summary>
    Task<ChatOperationStatus> AddRoomMembersAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default);

    /// <summary>Removes the caller from a non-managed channel.</summary>
    Task<ChatOperationStatus> LeaveRoomAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Sends a message (or inline quote-reply) idempotently and fans out after commit.</summary>
    Task<SendMessageResult> SendMessageAsync(
        RequestContext context,
        SendMessageCommand command,
        CancellationToken ct = default);

    /// <summary>Advances the caller's monotonic read cursor in a room.</summary>
    Task<ChatOperationStatus> MarkRoomReadAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>Joins room groups and returns authoritative room summaries for the caller.</summary>
    Task<SyncRoomsResult> SyncRoomsAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Returns state-based delta messages (<c>mod_seq &gt; sinceModSeq</c>) for a room.</summary>
    Task<SyncRoomResult> SyncRoomAsync(
        RequestContext context,
        RoomId roomId,
        long sinceModSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Returns an older keyset page of messages before <paramref name="beforeRoomSeq"/>.</summary>
    Task<GetRoomHistoryResult> GetRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default);
}
