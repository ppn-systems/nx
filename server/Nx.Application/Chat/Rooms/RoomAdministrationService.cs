// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;

namespace Nx.Application.Chat.Rooms;

/// <summary>
/// Checks the caller's permission, hands the change to the store and, after the commit, publishes the same events the
/// room services publish, plus the system message and a metadata refresh for everybody in the room.
/// </summary>
public sealed class RoomAdministrationService : IRoomAdministrationService
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 100;

    private readonly IRoomAdministrationStore _store;
    private readonly IRoomStore _roomStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IConnectionGroupMembership _realtimeGroups;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="RoomAdministrationService"/>.</summary>
    public RoomAdministrationService(
        IRoomAdministrationStore store,
        IRoomStore roomStore,
        IMemberDirectoryReader memberDirectory,
        IConnectionGroupMembership realtimeGroups,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeGroups);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);

        _store = store;
        _roomStore = roomStore;
        _memberDirectory = memberDirectory;
        _realtimeGroups = realtimeGroups;
        _chatNotifier = chatNotifier;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<AdministeredRoomRecord> Rooms, bool HasMore, PageTotal Total)> ListRoomsAsync(
        RequestContext context,
        string query,
        AdministeredRoomKindFilter kind,
        AdministeredRoomFilter filter,
        RoomId afterRoomId,
        int limit,
        int page = 0,
        AdministeredRoomSort sort = AdministeredRoomSort.Name,
        bool descending = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        OpStatus gate = await this.RequireAdministratorAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return (gate, [], false, default);
        }

        if (kind is not (AdministeredRoomKindFilter.Any or AdministeredRoomKindFilter.Public or AdministeredRoomKindFilter.Private)
            || !PageWindow.TryCreate(page, limit, !afterRoomId.IsEmpty, out PageWindow window)
            || !Enum.IsDefined(sort)
            || (!window.IsNumbered && (sort != AdministeredRoomSort.Name || descending)))
        {
            return (OpStatus.Invalid, [], false, default);
        }

        int size = window.IsNumbered ? window.Limit : ChatDomainPolicy.ClampPageLimit(limit, DefaultPageSize, MaxPageSize);
        AdministeredRoomQuery asked = new(
            query.Trim(),
            kind,
            filter,
            afterRoomId,
            size,
            _time.GetUtcNow().AddDays(-RoomAdministrationPolicy.InactiveAfterDays))
        {
            Numbered = window.IsNumbered,
            Offset = window.Offset,
            Sort = sort,
            Descending = descending,
        };
        (IReadOnlyList<AdministeredRoomRecord> rooms, PageTotal total) = await _store
            .ListRoomsAsync(context.OrganizationId, asked, ct)
            .ConfigureAwait(false);

        return rooms.Count > size ? (OpStatus.Ok, [.. rooms.Take(size)], true, total) : (OpStatus.Ok, rooms, false, total);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<RoomMemberSummaryRecord> Members, bool HasMore, PageTotal Total)> ListMembersAsync(
        RequestContext context,
        RoomId roomId,
        string query,
        MemberId afterMemberId,
        RoomMemberRole afterRole,
        int limit,
        int page = 0,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        OpStatus gate = await this.RequireAdministratorAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return (gate, [], false, default);
        }

        if (roomId.IsEmpty
            || !PageWindow.TryCreate(page, limit, !afterMemberId.IsEmpty || afterRole != default, out PageWindow window)
            || (!afterMemberId.IsEmpty && afterRole is not (RoomMemberRole.Member or RoomMemberRole.Moderator or RoomMemberRole.Owner)))
        {
            return (OpStatus.Invalid, [], false, default);
        }

        int size = window.IsNumbered ? window.Limit : ChatDomainPolicy.ClampPageLimit(limit, MaxPageSize, MaxPageSize);
        (OpStatus status, IReadOnlyList<RoomMemberSummaryRecord> members, PageTotal total) = await _store
            .ListMembersAsync(context.OrganizationId, roomId, context.MemberId, query.Trim(), afterMemberId, afterRole, size, _time.GetUtcNow(), window.IsNumbered ? window.Offset : null, ct)
            .ConfigureAwait(false);

        return members.Count > size ? (status, [.. members.Take(size)], true, total) : (status, members, false, total);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetRoleAsync(
        RequestContext context,
        RoomId roomId,
        MemberId memberId,
        RoomMemberRole role,
        CancellationToken ct = default)
    {
        OpStatus gate = await this.RequireAdministratorAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (roomId.IsEmpty || memberId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        // An owner who cannot sign in would leave the room without one.
        if (role == RoomMemberRole.Owner)
        {
            (OpStatus targetStatus, _) = await OrganizationMemberValidator
                .ValidateTargetMembersAsync(_memberDirectory, context.OrganizationId, [memberId], rejectInactiveTargets: true, ct)
                .ConfigureAwait(false);
            if (targetStatus != OpStatus.Ok)
            {
                return targetStatus;
            }
        }

        AdministeredRoomChange change = await _store
            .SetRoleAsync(context.OrganizationId, roomId, context.MemberId, memberId, role, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        await this.PublishAsync(context.OrganizationId, roomId, change).ConfigureAwait(false);
        return change.Status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> AddMembersAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        OpStatus gate = await this.RequireAdministratorAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (roomId.IsEmpty || memberIds.Count == 0 || memberIds.Count > ChatDomainPolicy.MaxMemberIdsPerRequest)
        {
            return OpStatus.Invalid;
        }

        (OpStatus targetStatus, List<MemberId> validatedIds) = await OrganizationMemberValidator
            .ValidateTargetMembersAsync(_memberDirectory, context.OrganizationId, memberIds, rejectInactiveTargets: true, ct)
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

            AdministeredRoomChange change = await _store
                .AddMembersAsync(context.OrganizationId, roomId, context.MemberId, validatedIds, _time.GetUtcNow(), ct)
                .ConfigureAwait(false);

            // The write has committed: a cancelled request must not stop before the members are in the room's group.
            foreach (MemberId addedId in change.Affected)
            {
                await _realtimeGroups
                    .AddMemberAndSettleAsync(watches[addedId], _roomStore, context.OrganizationId, addedId, roomId, CancellationToken.None)
                    .ConfigureAwait(false);
                await this.NotifyAsync(context.OrganizationId, addedId, roomId, RoomListChangeKind.Joined).ConfigureAwait(false);
            }

            foreach (ClosedRoomInvitation invitation in change.SettledInvitations)
            {
                await _chatNotifier.PublishContactsChangedAsync(
                    context.OrganizationId,
                    invitation.InviteeId,
                    CancellationToken.None).ConfigureAwait(false);
            }

            await this.PublishAsync(context.OrganizationId, roomId, change).ConfigureAwait(false);
            return change.Status;
        }
        finally
        {
            foreach (IRoomGroupWatch watch in watches.Values)
            {
                watch.Dispose();
            }
        }
    }

    /// <inheritdoc />
    public async Task<OpStatus> RemoveMemberAsync(RequestContext context, RoomId roomId, MemberId memberId, CancellationToken ct = default)
    {
        OpStatus gate = await this.RequireAdministratorAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (roomId.IsEmpty || memberId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        AdministeredRoomChange change = await _store
            .RemoveMemberAsync(context.OrganizationId, roomId, context.MemberId, memberId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        if (change.Status != OpStatus.Ok)
        {
            return change.Status;
        }

        // Out of the group before the system message goes out: what follows is not for the removed member.
        await _realtimeGroups.RemoveMemberFromRoomGroupAsync(context.OrganizationId, memberId, roomId, CancellationToken.None).ConfigureAwait(false);
        await this.NotifyAsync(context.OrganizationId, memberId, roomId, RoomListChangeKind.Left).ConfigureAwait(false);
        if (!change.CancelledInvitationId.IsEmpty)
        {
            await _chatNotifier.PublishContactsChangedAsync(
                context.OrganizationId,
                memberId,
                CancellationToken.None).ConfigureAwait(false);
        }

        await this.PublishAsync(context.OrganizationId, roomId, change).ConfigureAwait(false);
        return change.Status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetClosedAsync(RequestContext context, RoomId roomId, bool isClosed, CancellationToken ct = default)
    {
        OpStatus gate = await this.RequireAdministratorAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (roomId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        AdministeredRoomChange change = await _store
            .SetClosedAsync(context.OrganizationId, roomId, context.MemberId, isClosed, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        await this.PublishAsync(context.OrganizationId, roomId, change).ConfigureAwait(false);
        return change.Status;
    }

    private async Task<OpStatus> RequireAdministratorAsync(RequestContext context, CancellationToken ct)
    {
        (OpStatus callerStatus, _) = await CallerRoomAccessGuard.RequireActiveCallerAsync(_memberDirectory, context, ct).ConfigureAwait(false);
        return callerStatus != OpStatus.Ok
            ? callerStatus
            : RoomAdministrationPolicy.CanAdminister(context.Permissions) ? OpStatus.Ok : OpStatus.Forbidden;
    }

    private async Task PublishAsync(OrganizationId organizationId, RoomId roomId, AdministeredRoomChange change)
    {
        if (change.Event is not { } message)
        {
            return;
        }

        await _chatNotifier.PublishRoomMessageCreatedAsync(organizationId, message, excludeConnectionKey: null, CancellationToken.None).ConfigureAwait(false);
        IReadOnlyList<RoomMemberRecord> members = await _roomStore.ListRoomMembersAsync(organizationId, roomId, CancellationToken.None).ConfigureAwait(false);
        foreach (RoomMemberRecord member in members)
        {
            await this.NotifyAsync(organizationId, member.MemberId, roomId, RoomListChangeKind.MetadataUpdated).ConfigureAwait(false);
        }
    }

    private Task NotifyAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind kind)
        => _chatNotifier.PublishRoomListChangedAsync(
            organizationId,
            memberId,
            roomId,
            kind,
            ct: CancellationToken.None);
}
