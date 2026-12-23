// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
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
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>
/// Application service managing group and channel room invitations.
/// </summary>
public sealed class RoomInvitationService : IRoomInvitationService
{
    private readonly IRoomInvitationStore _invitationStore;
    private readonly IRoomStore _roomStore;
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IRoomPreferenceStore _roomPreferenceStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IRealtimeGroupManager _realtimeGroups;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="RoomInvitationService"/>.</summary>
    public RoomInvitationService(
        IRoomInvitationStore invitationStore,
        IRoomStore roomStore,
        IRoomAccessStore roomAccessStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimeGroupManager realtimeGroups,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time,
        IRoomPreferenceStore roomPreferenceStore)
    {
        ArgumentNullException.ThrowIfNull(invitationStore);
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeGroups);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(roomPreferenceStore);

        _invitationStore = invitationStore;
        _roomStore = roomStore;
        _roomAccessStore = roomAccessStore;
        _roomPreferenceStore = roomPreferenceStore;
        _memberDirectory = memberDirectory;
        _realtimeGroups = realtimeGroups;
        _chatNotifier = chatNotifier;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SendRoomInvitationAsync(
        RequestContext context,
        RoomId roomId,
        MemberId inviteeMemberId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || !ContactDomainPolicy.IsValidPeer(context.MemberId, inviteeMemberId))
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

        OpStatus access = RoomAuthorizer.ResolveAddMembersAccess(context.Permissions, context.Role, actor.Room!, actor.Membership);
        if (access != OpStatus.Ok)
        {
            return access;
        }

        MemberRecord? invitee = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, inviteeMemberId, ct)
            .ConfigureAwait(false);
        if (invitee is null)
        {
            return OpStatus.NotFound;
        }

        if (invitee.Status != MemberStatus.Active)
        {
            return OpStatus.Forbidden;
        }

        RoomMemberRecord? existingMember = await _roomStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, inviteeMemberId, ct)
            .ConfigureAwait(false);
        if (existingMember is not null)
        {
            return OpStatus.Conflict;
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        (bool created, RoomInvitationId invitationId) = await _invitationStore
            .CreateRoomInvitationAsync(
                context.OrganizationId,
                RoomInvitationId.NewVersion7(),
                roomId,
                context.MemberId,
                inviteeMemberId,
                nowUtc,
                ct)
            .ConfigureAwait(false);

        if (!created)
        {
            return OpStatus.Conflict;
        }

        await _chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            inviteeMemberId,
            ContactsChangeKind.RoomInvitationReceived,
            invitationId.Value,
            ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> RespondRoomInvitationAsync(
        RequestContext context,
        RoomInvitationId invitationId,
        bool accept,
        CancellationToken ct = default)
    {
        if (invitationId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        (OpStatus callerStatus, _) = await CallerRoomAccessGuard
            .RequireActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return callerStatus;
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        MemberId inviterId;
        RoomInvitationAction action = RoomInvitationTransitions.ActionFor(accept);
        if (action == RoomInvitationAction.Accept)
        {
            using IRoomGroupWatch watch = _realtimeGroups.WatchMemberRooms(context.OrganizationId, context.MemberId);
            RoomInvitationAcceptResult result = await _invitationStore
                .AcceptRoomInvitationAsync(context.OrganizationId, invitationId, context.MemberId, nowUtc, ct)
                .ConfigureAwait(false);
            if (result.Status != RoomInvitationAcceptStatus.Accepted)
            {
                return OpStatus.NotFound;
            }

            inviterId = result.InviterId;
            RoomId roomId = result.RoomId;

            if (result.MemberAdded && !result.AllowNewMemberHistory && result.RoomLastSeq > 0)
            {
                _ = await _roomPreferenceStore
                    .ClearRoomHistoryAsync(context.OrganizationId, roomId, context.MemberId, result.RoomLastSeq, ct)
                    .ConfigureAwait(false);
            }

            await _realtimeGroups
                .AddMemberAndSettleAsync(watch, _roomStore, context.OrganizationId, context.MemberId, roomId, ct)
                .ConfigureAwait(false);
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                roomId,
                RoomListChangeKind.Joined,
                metadataVersion: result.RoomMetadataVersion,
                ct: ct).ConfigureAwait(false);
        }
        else
        {
            (bool updated, RoomId _, MemberId declinedInviterId) = await _invitationStore
                .RespondRoomInvitationAsync(context.OrganizationId, invitationId, context.MemberId, accept: false, nowUtc, ct)
                .ConfigureAwait(false);
            if (!updated)
            {
                return OpStatus.NotFound;
            }

            inviterId = declinedInviterId;
        }

        await _chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            context.MemberId,
            ContactsChangeKind.RoomInvitationUpdated,
            invitationId.Value,
            ct).ConfigureAwait(false);
        if (!inviterId.IsEmpty)
        {
            await _chatNotifier.PublishContactsChangedAsync(
                context.OrganizationId,
                inviterId,
                ContactsChangeKind.RoomInvitationUpdated,
                invitationId.Value,
                ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }
}
