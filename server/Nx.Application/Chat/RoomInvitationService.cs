// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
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
    private readonly IRoomPreferenceStore? _roomPreferenceStore;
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
        IRoomPreferenceStore? roomPreferenceStore = null)
    {
        ArgumentNullException.ThrowIfNull(invitationStore);
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeGroups);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);

        this._invitationStore = invitationStore;
        this._roomStore = roomStore;
        this._roomAccessStore = roomAccessStore;
        this._roomPreferenceStore = roomPreferenceStore;
        this._memberDirectory = memberDirectory;
        this._realtimeGroups = realtimeGroups;
        this._chatNotifier = chatNotifier;
        this._time = time;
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
            .RequireRoomActorAsync(this._memberDirectory, this._roomAccessStore, context, roomId, ct)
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

        MemberRecord? invitee = await this._memberDirectory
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

        RoomMemberRecord? existingMember = await this._roomStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, inviteeMemberId, ct)
            .ConfigureAwait(false);
        if (existingMember is not null)
        {
            return OpStatus.Conflict;
        }

        DateTimeOffset nowUtc = this._time.GetUtcNow();
        (bool created, RoomInvitationId invitationId) = await this._invitationStore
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

        await this._chatNotifier.PublishContactsChangedAsync(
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
            .RequireActiveCallerAsync(this._memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return callerStatus;
        }

        DateTimeOffset nowUtc = this._time.GetUtcNow();
        MemberId inviterId;
        RoomInvitationAction action = RoomInvitationTransitions.ActionFor(accept);
        if (action == RoomInvitationAction.Accept)
        {
            RoomInvitationAcceptResult result = await this._invitationStore
                .AcceptRoomInvitationAsync(context.OrganizationId, invitationId, context.MemberId, nowUtc, ct)
                .ConfigureAwait(false);
            if (result.Status != RoomInvitationAcceptStatus.Accepted)
            {
                return OpStatus.NotFound;
            }

            inviterId = result.InviterId;
            RoomId roomId = result.RoomId;

            if (result.MemberAdded && !result.AllowNewMemberHistory && this._roomPreferenceStore is not null && result.RoomLastSeq > 0)
            {
                _ = await this._roomPreferenceStore
                    .ClearRoomHistoryAsync(context.OrganizationId, roomId, context.MemberId, result.RoomLastSeq, ct)
                    .ConfigureAwait(false);
            }

            await this._realtimeGroups
                .AddMemberToRoomGroupAsync(context.OrganizationId, context.MemberId, roomId, ct)
                .ConfigureAwait(false);
            await this._chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                roomId,
                RoomListChangeKind.Joined,
                metadataVersion: result.RoomMetadataVersion,
                ct: ct).ConfigureAwait(false);
        }
        else
        {
            (bool updated, RoomId _, MemberId declinedInviterId) = await this._invitationStore
                .RespondRoomInvitationAsync(context.OrganizationId, invitationId, context.MemberId, accept: false, nowUtc, ct)
                .ConfigureAwait(false);
            if (!updated)
            {
                return OpStatus.NotFound;
            }

            inviterId = declinedInviterId;
        }

        await this._chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            context.MemberId,
            ContactsChangeKind.RoomInvitationUpdated,
            invitationId.Value,
            ct).ConfigureAwait(false);
        if (!inviterId.IsEmpty)
        {
            await this._chatNotifier.PublishContactsChangedAsync(
                context.OrganizationId,
                inviterId,
                ContactsChangeKind.RoomInvitationUpdated,
                invitationId.Value,
                ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }
}
