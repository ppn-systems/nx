// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>
/// Serves room summary synchronization, delta timeline catch-up, and keyset history pagination.
/// The store's SQL is the primary visibility filter (expired and cleared-before rows are never selected for the calling member);
/// <see cref="ChatDomainPolicy.FilterVisibleMessages"/> stays as a defensive second check at this service boundary.
/// </summary>
public sealed class RoomSyncService : IRoomSyncService
{
    private readonly IRoomStore _roomStore;
    private readonly IRoomTimelineStore _timelineStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IRealtimeGroupManager _realtimeGroups;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="RoomSyncService"/>.</summary>
    public RoomSyncService(
        IRoomStore roomStore,
        IRoomTimelineStore timelineStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimeGroupManager realtimeGroups,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(timelineStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeGroups);

        _roomStore = roomStore;
        _timelineStore = timelineStore;
        _memberDirectory = memberDirectory;
        _realtimeGroups = realtimeGroups;
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<SyncRoomsResult> SyncRoomsAsync(RequestContext context, CancellationToken ct = default)
    {
        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new SyncRoomsResult { Status = OpStatus.Forbidden };
        }

        IReadOnlyList<RoomSummaryRecord> rooms = await _timelineStore
            .SyncRoomsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (context.ConnectionKey != 0 && rooms.Count > 0)
        {
            List<RoomId> roomIds = new(rooms.Count);
            for (int i = 0; i < rooms.Count; i++)
            {
                roomIds.Add(rooms[i].RoomId);
            }

            await _realtimeGroups
                .JoinRoomGroupsAsync(context.ConnectionKey, context.OrganizationId, roomIds, ct)
                .ConfigureAwait(false);
        }

        return new SyncRoomsResult
        {
            Status = OpStatus.Ok,
            Rooms = rooms,
        };
    }

    /// <inheritdoc />
    public async Task<SyncRoomResult> SyncRoomAsync(
        RequestContext context,
        RoomId roomId,
        long sinceModSeq,
        int limit,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return new SyncRoomResult { Status = OpStatus.Invalid };
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new SyncRoomResult { Status = OpStatus.Forbidden };
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return new SyncRoomResult { Status = OpStatus.NotFound };
        }

        RoomMemberRecord? membership = await _roomStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (membership is null)
        {
            return new SyncRoomResult { Status = ChatDomainPolicy.ResolveNonMemberStatus(room.Kind) };
        }

        long normalizedSince = Math.Max(0L, sinceModSeq);
        int normalizedLimit = ChatDomainPolicy.ClampPageLimit(
            limit,
            ChatDomainPolicy.DefaultSyncLimit,
            ChatDomainPolicy.MaxSyncLimit);

        (long headSeq, bool limited, IReadOnlyList<MessageRecord> messages) = await _timelineStore
            .SyncRoomDeltaAsync(context.OrganizationId, roomId, context.MemberId, normalizedSince, normalizedLimit, ct)
            .ConfigureAwait(false);

        return new SyncRoomResult
        {
            Status = OpStatus.Ok,
            RoomId = roomId,
            HeadSeq = headSeq,
            Limited = limited,
            Messages = ChatDomainPolicy.FilterVisibleMessages(
                membership,
                ChatDomainPolicy.SanitizeRecalledMessages(messages),
                _time.GetUtcNow()),
        };
    }

    /// <inheritdoc />
    public async Task<GetRoomHistoryResult> GetRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return new GetRoomHistoryResult { Status = OpStatus.Invalid };
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new GetRoomHistoryResult { Status = OpStatus.Forbidden };
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return new GetRoomHistoryResult { Status = OpStatus.NotFound };
        }

        RoomMemberRecord? membership = await _roomStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (membership is null)
        {
            return new GetRoomHistoryResult { Status = ChatDomainPolicy.ResolveNonMemberStatus(room.Kind) };
        }

        long normalizedBefore = beforeRoomSeq <= 0 ? long.MaxValue : beforeRoomSeq;
        int normalizedLimit = ChatDomainPolicy.ClampPageLimit(
            limit,
            ChatDomainPolicy.DefaultHistoryLimit,
            ChatDomainPolicy.MaxHistoryLimit);

        (bool hasMore, IReadOnlyList<MessageRecord> messages) = await _timelineStore
            .GetRoomHistoryBeforeAsync(context.OrganizationId, roomId, context.MemberId, normalizedBefore, normalizedLimit, ct)
            .ConfigureAwait(false);

        return new GetRoomHistoryResult
        {
            Status = OpStatus.Ok,
            RoomId = roomId,
            HasMore = hasMore,
            Messages = ChatDomainPolicy.FilterVisibleMessages(
                membership,
                ChatDomainPolicy.SanitizeRecalledMessages(messages),
                _time.GetUtcNow()),
        };
    }
}
