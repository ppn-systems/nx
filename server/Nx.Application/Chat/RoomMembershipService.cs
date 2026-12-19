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
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>Manages the membership of existing rooms: joining, adding members, and leaving.</summary>
public sealed class RoomMembershipService : IRoomMembershipService
{
    private readonly IRoomStore _roomStore;
    private readonly IRoomPreferenceStore? _roomPreferenceStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IRealtimeGroupManager _realtimeGroups;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="RoomMembershipService"/>.</summary>
    public RoomMembershipService(
        IRoomStore roomStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimeGroupManager realtimeGroups,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time,
        IRoomPreferenceStore? roomPreferenceStore = null)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeGroups);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);

        _roomStore = roomStore;
        _roomPreferenceStore = roomPreferenceStore;
        _memberDirectory = memberDirectory;
        _realtimeGroups = realtimeGroups;
        _chatNotifier = chatNotifier;
        _time = time;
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

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Forbidden;
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null || room.Kind == RoomKind.PrivateChannel)
        {
            return OpStatus.NotFound;
        }

        if (room.Kind == RoomKind.Direct)
        {
            return OpStatus.Invalid;
        }

        if (room.ArchivedAt is not null)
        {
            return OpStatus.Forbidden;
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        (bool joined, int metadataVersion) = await _roomStore
            .JoinPublicChannelAsync(context.OrganizationId, roomId, context.MemberId, nowUtc, ct)
            .ConfigureAwait(false);

        await _realtimeGroups.AddMemberToRoomGroupAsync(context.OrganizationId, context.MemberId, roomId, ct).ConfigureAwait(false);

        if (joined)
        {
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                roomId,
                RoomListChangeKind.Joined,
                metadataVersion: metadataVersion,
                ct: ct).ConfigureAwait(false);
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

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Forbidden;
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return OpStatus.NotFound;
        }

        RoomMemberRecord? callerMembership = await _roomStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);

        OpStatus access = RoomAuthorizer.ResolveAddMembersAccess(context.Permissions, context.Role, room, callerMembership);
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

        DateTimeOffset nowUtc = _time.GetUtcNow();
        IReadOnlyList<MemberId> added = await _roomStore
            .AddRoomMembersAsync(context.OrganizationId, roomId, validatedIds, nowUtc, ct)
            .ConfigureAwait(false);

        if (!room.AllowNewMemberHistory && _roomPreferenceStore is not null && room.LastSeq > 0 && added.Count > 0)
        {
            _ = await _roomPreferenceStore
                .ClearRoomHistoryForMembersAsync(context.OrganizationId, roomId, added, room.LastSeq, ct)
                .ConfigureAwait(false);
        }

        for (int i = 0; i < added.Count; i++)
        {
            MemberId addedId = added[i];
            await _realtimeGroups.AddMemberToRoomGroupAsync(context.OrganizationId, addedId, roomId, ct).ConfigureAwait(false);
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                addedId,
                roomId,
                RoomListChangeKind.Joined,
                metadataVersion: room.MetadataVersion,
                ct: ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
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

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Forbidden;
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return OpStatus.NotFound;
        }

        RoomMemberRecord? membership = await _roomStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (membership is null)
        {
            return ChatDomainPolicy.ResolveNonMemberStatus(room.Kind);
        }

        if (room.Kind == RoomKind.Direct)
        {
            return OpStatus.Invalid;
        }

        if (!string.IsNullOrWhiteSpace(room.ManagedSource))
        {
            return OpStatus.Forbidden;
        }

        bool removed = await _roomStore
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
        }

        return OpStatus.Ok;
    }
}
