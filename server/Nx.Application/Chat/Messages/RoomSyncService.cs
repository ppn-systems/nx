// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;

namespace Nx.Application.Chat.Messages;

/// <summary>
/// Serves room summary synchronization, delta timeline catch-up, and keyset history pagination.
/// The store's SQL is the primary visibility filter (expired and cleared-before rows are never selected for the calling member);
/// <see cref="ChatDomainPolicy.FilterVisibleMessages"/> stays as a defensive second check at this service boundary.
/// </summary>
public sealed class RoomSyncService : IRoomSyncService
{
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IRoomTimelineStore _timelineStore;
    private readonly IRoomStore _roomStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IConnectionGroupMembership _realtimeGroups;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="RoomSyncService"/>.</summary>
    public RoomSyncService(
        IRoomAccessStore roomAccessStore,
        IRoomTimelineStore timelineStore,
        IMemberDirectoryReader memberDirectory,
        IConnectionGroupMembership realtimeGroups,
        TimeProvider time,
        IRoomStore roomStore)
    {
        ArgumentNullException.ThrowIfNull(roomAccessStore);
        ArgumentNullException.ThrowIfNull(timelineStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeGroups);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(roomStore);

        _roomAccessStore = roomAccessStore;
        _timelineStore = timelineStore;
        _memberDirectory = memberDirectory;
        _realtimeGroups = realtimeGroups;
        _time = time;
        _roomStore = roomStore;
    }

    /// <inheritdoc />
    public async Task<SyncRoomsResult> SyncRoomsAsync(RequestContext context, CancellationToken ct = default)
    {
        (OpStatus callerStatus, MemberRecord? _) = await CallerRoomAccessGuard
            .RequireActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return new SyncRoomsResult { Status = callerStatus };
        }

        // Opened before the read: a removal that commits after it is recorded here.
        using IRoomGroupWatch? watch = context.ConnectionKey != 0
            ? _realtimeGroups.WatchMemberRooms(context.OrganizationId, context.MemberId)
            : null;
        IReadOnlyList<RoomSummaryRecord> rooms = await _timelineStore
            .SyncRoomsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (watch is not null && rooms.Count > 0)
        {
            List<RoomId> roomIds = new(rooms.Count);
            for (int i = 0; i < rooms.Count; i++)
            {
                roomIds.Add(rooms[i].RoomId);
            }

            await _realtimeGroups
                .JoinRoomsAndSettleAsync(watch, _roomStore, context.ConnectionKey, context.OrganizationId, context.MemberId, roomIds, ct)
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
        long lowestHeldSeq = 0,
        CancellationToken ct = default)
    {
        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct: ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return new SyncRoomResult { Status = access.Status };
        }

        RoomMemberRecord membership = access.Membership!;

        long normalizedSince = Math.Max(0L, sinceModSeq);
        int normalizedLimit = ChatDomainPolicy.ClampPageLimit(
            limit,
            ChatDomainPolicy.DefaultSyncLimit,
            ChatDomainPolicy.MaxSyncLimit);

        RoomDelta delta = await _timelineStore
            .SyncRoomDeltaAsync(context.OrganizationId, roomId, context.MemberId, normalizedSince, normalizedLimit, Math.Max(0L, lowestHeldSeq), ct)
            .ConfigureAwait(false);

        return new SyncRoomResult
        {
            Status = OpStatus.Ok,
            HasMore = delta.Limited,
            ClearedUpToSeq = delta.ClearedUpToSeq,
            HiddenMessageIds = delta.HiddenMessageIds,
            Messages = ChatDomainPolicy.FilterVisibleMessages(
                membership,
                ChatDomainPolicy.SanitizeRecalledMessages(delta.Messages),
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
        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct: ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return new GetRoomHistoryResult { Status = access.Status };
        }

        RoomMemberRecord membership = access.Membership!;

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
            HasMore = hasMore,
            BeforeRoomSeq = normalizedBefore,
            Messages = ChatDomainPolicy.FilterVisibleMessages(
                membership,
                ChatDomainPolicy.SanitizeRecalledMessages(messages),
                _time.GetUtcNow()),
        };
    }

    /// <inheritdoc />
    public async Task<GetRoomHistoryResult> GetRoomHistoryAroundAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        int limit,
        CancellationToken ct = default)
    {
        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct: ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return new GetRoomHistoryResult { Status = access.Status };
        }

        RoomMemberRecord membership = access.Membership!;

        int normalizedLimit = ChatDomainPolicy.ClampPageLimit(
            limit,
            ChatDomainPolicy.DefaultHistoryLimit,
            ChatDomainPolicy.MaxHistoryLimit);

        // Half a page of newer rows at most, so the message is always in the page.
        (long before, bool hasMore, IReadOnlyList<MessageRecord> messages) = await _timelineStore
            .GetRoomHistoryAroundAsync(context.OrganizationId, roomId, context.MemberId, messageId, Math.Max(1, normalizedLimit / 2), normalizedLimit, ct)
            .ConfigureAwait(false);

        IReadOnlyList<MessageRecord> visible = ChatDomainPolicy.FilterVisibleMessages(
            membership,
            ChatDomainPolicy.SanitizeRecalledMessages(messages),
            _time.GetUtcNow());
        if (!visible.Any(m => m.Id == messageId))
        {
            return new GetRoomHistoryResult { Status = OpStatus.Ok };
        }

        return new GetRoomHistoryResult
        {
            Status = OpStatus.Ok,
            HasMore = hasMore,
            BeforeRoomSeq = before,
            Messages = visible,
        };
    }
}
