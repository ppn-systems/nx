// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>Manages the membership of existing rooms: joining, adding members, and leaving.</summary>
public sealed class RoomMembershipService : IRoomMembershipService
{
    private const int PublicChannelPageSize = 50;

    private readonly IRoomStore _roomStore;
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IRealtimeGroupManager _realtimeGroups;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="RoomMembershipService"/>.</summary>
    public RoomMembershipService(
        IRoomStore roomStore,
        IRoomAccessStore roomAccessStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimeGroupManager realtimeGroups,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeGroups);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);

        _roomStore = roomStore;
        _roomAccessStore = roomAccessStore;
        _memberDirectory = memberDirectory;
        _realtimeGroups = realtimeGroups;
        _chatNotifier = chatNotifier;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<PublicChannelRecord> Channels, bool HasMore)> ListPublicChannelsAsync(
        RequestContext context,
        string nameQuery,
        RoomId afterRoomId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nameQuery);

        if (!context.Permissions.HasPermission(Permissions.ChatChannelJoinPublic))
        {
            return (OpStatus.Forbidden, [], false);
        }

        (OpStatus callerStatus, _) = await CallerRoomAccessGuard
            .RequireActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return (callerStatus, [], false);
        }

        int size = ChatDomainPolicy.ClampPageLimit(limit, PublicChannelPageSize, PublicChannelPageSize);

        // One row more than the page says whether another page follows.
        IReadOnlyList<PublicChannelRecord> channels = await _roomStore
            .ListPublicChannelsAsync(context.OrganizationId, context.MemberId, nameQuery.Trim(), afterRoomId, size + 1, ct)
            .ConfigureAwait(false);

        return channels.Count > size
            ? (OpStatus.Ok, [.. channels.Take(size)], true)
            : (OpStatus.Ok, channels, false);
    }

    /// <inheritdoc />
    public async Task<OpStatus> JoinPublicChannelAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        if (!context.Permissions.HasPermission(Permissions.ChatChannelJoinPublic))
        {
            return OpStatus.Forbidden;
        }

        (OpStatus callerStatus, _) = await CallerRoomAccessGuard
            .RequireActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return callerStatus;
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null || room.ArchivedAt is not null || room.Kind == RoomKind.PrivateChannel)
        {
            return OpStatus.NotFound;
        }

        if (room.Kind == RoomKind.Direct)
        {
            return OpStatus.Invalid;
        }

        if (room.ClosedAt is not null)
        {
            return OpStatus.Forbidden;
        }

        using IRoomGroupWatch watch = _realtimeGroups.WatchMemberRooms(context.OrganizationId, context.MemberId);
        DateTimeOffset nowUtc = _time.GetUtcNow();
        (bool joined, int metadataVersion, RoomInvitationId settledInvitationId) = await _roomStore
            .JoinPublicChannelAsync(context.OrganizationId, roomId, context.MemberId, nowUtc, ct)
            .ConfigureAwait(false);

        await _realtimeGroups.AddMemberAndSettleAsync(watch, _roomStore, context.OrganizationId, context.MemberId, roomId, ct).ConfigureAwait(false);

        if (!joined)
        {
            OpStatus refusal = await this.ResolveRefusedNewcomerAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
            if (refusal != OpStatus.Ok)
            {
                return refusal;
            }
        }

        if (joined)
        {
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                roomId,
                RoomListChangeKind.Joined,
                metadataVersion: metadataVersion,
                ct: ct).ConfigureAwait(false);
            await _chatNotifier.PublishRoomMembersChangedAsync(context.OrganizationId, roomId, context.ConnectionKey, ct).ConfigureAwait(false);
        }

        if (!settledInvitationId.IsEmpty)
        {
            await _chatNotifier.PublishContactsChangedAsync(
                context.OrganizationId,
                context.MemberId,
                ContactsChangeKind.RoomInvitationUpdated,
                settledInvitationId.Value,
                ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> AddRoomMembersAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        if (roomId.IsEmpty || memberIds.Count == 0)
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck actor = await CallerRoomAccessGuard
            .RequireRoomActorAsync(_roomAccessStore, context, roomId, ct)
            .ConfigureAwait(false);
        if (!actor.IsOk)
        {
            return actor.Status;
        }

        RoomRecord room = actor.Room!;

        OpStatus access = RoomAuthorizer.ResolveAddMembersAccess(context.Permissions, context.Role, room, actor.Membership);
        if (access != OpStatus.Ok)
        {
            return access;
        }

        (OpStatus targetStatus, List<MemberId> validatedIds) = await OrganizationMemberValidator
            .ValidateTargetMembersAsync(
                _memberDirectory,
                context.OrganizationId,
                memberIds,
                rejectInactiveTargets: true,
                ct)
            .ConfigureAwait(false);
        if (targetStatus != OpStatus.Ok)
        {
            return targetStatus;
        }

        // One watch per requested member, opened before the write: which of them are added is known only after it.
        Dictionary<MemberId, IRoomGroupWatch> watches = new(validatedIds.Count);
        try
        {
            foreach (MemberId memberId in validatedIds)
            {
                watches[memberId] = _realtimeGroups.WatchMemberRooms(context.OrganizationId, memberId);
            }

            DateTimeOffset nowUtc = _time.GetUtcNow();
            (IReadOnlyList<MemberId> added, IReadOnlyList<ClosedRoomInvitation> settled) = await _roomStore
                .AddRoomMembersAsync(context.OrganizationId, roomId, validatedIds, nowUtc, ct)
                .ConfigureAwait(false);

            // The store adds nobody to a room closed or deleted since it was read; say so instead of reporting success.
            if (added.Count == 0)
            {
                OpStatus refusal = await this.ResolveRefusedNewcomerAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
                if (refusal != OpStatus.Ok)
                {
                    return refusal;
                }
            }

            for (int i = 0; i < added.Count; i++)
            {
                MemberId addedId = added[i];
                await _realtimeGroups
                    .AddMemberAndSettleAsync(watches[addedId], _roomStore, context.OrganizationId, addedId, roomId, ct)
                    .ConfigureAwait(false);
                await _chatNotifier.PublishRoomListChangedAsync(
                    context.OrganizationId,
                    addedId,
                    roomId,
                    RoomListChangeKind.Joined,
                    metadataVersion: room.MetadataVersion,
                    ct: ct).ConfigureAwait(false);
            }

            if (added.Count > 0)
            {
                await _chatNotifier.PublishRoomMembersChangedAsync(context.OrganizationId, roomId, context.ConnectionKey, ct).ConfigureAwait(false);
            }

            foreach (ClosedRoomInvitation invitation in settled)
            {
                await _chatNotifier.PublishContactsChangedAsync(
                    context.OrganizationId,
                    invitation.InviteeId,
                    ContactsChangeKind.RoomInvitationUpdated,
                    invitation.InvitationId.Value,
                    ct).ConfigureAwait(false);
            }
        }
        finally
        {
            foreach (IRoomGroupWatch watch in watches.Values)
            {
                watch.Dispose();
            }
        }

        return OpStatus.Ok;
    }

    /// <summary>
    /// The answer after the store added nobody: what a missing or closed room answers, or <see cref="OpStatus.Ok"/>
    /// when everyone asked for is a member already.
    /// </summary>
    private async Task<OpStatus> ResolveRefusedNewcomerAsync(OrganizationId organizationId, RoomId roomId, CancellationToken ct)
    {
        RoomRecord? current = await _roomStore.GetRoomAsync(organizationId, roomId, ct).ConfigureAwait(false);
        if (current is null || current.ArchivedAt is not null)
        {
            return OpStatus.NotFound;
        }

        return current.ClosedAt is not null ? OpStatus.Forbidden : OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> LeaveRoomAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct: ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        RoomRecord room = access.Room!;

        if (room.Kind == RoomKind.Direct)
        {
            return OpStatus.Invalid;
        }

        if (!string.IsNullOrWhiteSpace(room.ManagedSource))
        {
            return OpStatus.Forbidden;
        }

        (bool removed, RoomInvitationId cancelledInvitationId) = await _roomStore
            .LeaveRoomAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (removed)
        {
            await _realtimeGroups.RemoveMemberFromRoomGroupAsync(context.OrganizationId, context.MemberId, roomId, ct).ConfigureAwait(false);
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                roomId,
                RoomListChangeKind.Left,
                metadataVersion: room.MetadataVersion,
                ct: ct).ConfigureAwait(false);
            await _chatNotifier.PublishRoomMembersChangedAsync(context.OrganizationId, roomId, context.ConnectionKey, ct).ConfigureAwait(false);
        }

        if (!cancelledInvitationId.IsEmpty)
        {
            await _chatNotifier.PublishContactsChangedAsync(
                context.OrganizationId,
                context.MemberId,
                ContactsChangeKind.RoomInvitationUpdated,
                cancelledInvitationId.Value,
                ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }
}
