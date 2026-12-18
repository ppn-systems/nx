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
using Nx.Contracts.Identity;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>
/// Application service managing intra-organization contacts, friend requests,
/// group invitations, and stranger direct-messaging privacy.
/// </summary>
public sealed class ContactRelationshipService : IContactRelationshipService
{
    private readonly IFriendshipStore _friendshipStore;
    private readonly IDirectMessagePolicyStore _directMessagePolicyStore;
    private readonly IRoomInvitationStore _invitationStore;
    private readonly IRoomStore _roomStore;
    private readonly IRoomPreferenceStore? _roomPreferenceStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IRealtimeGroupManager _realtimeGroups;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="ContactRelationshipService"/>.</summary>
    public ContactRelationshipService(
        IFriendshipStore friendshipStore,
        IDirectMessagePolicyStore directMessagePolicyStore,
        IRoomInvitationStore invitationStore,
        IRoomStore roomStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimeGroupManager realtimeGroups,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time,
        IRoomPreferenceStore? roomPreferenceStore = null)
    {
        ArgumentNullException.ThrowIfNull(friendshipStore);
        ArgumentNullException.ThrowIfNull(directMessagePolicyStore);
        ArgumentNullException.ThrowIfNull(invitationStore);
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeGroups);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);

        _friendshipStore = friendshipStore;
        _directMessagePolicyStore = directMessagePolicyStore;
        _invitationStore = invitationStore;
        _roomStore = roomStore;
        _roomPreferenceStore = roomPreferenceStore;
        _memberDirectory = memberDirectory;
        _realtimeGroups = realtimeGroups;
        _chatNotifier = chatNotifier;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<SyncContactsResult> SyncContactsAsync(RequestContext context, CancellationToken ct = default)
    {
        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new SyncContactsResult { Status = OpStatus.Forbidden };
        }

        bool allowStrangers = await _directMessagePolicyStore
            .GetAllowStrangerMessagesAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        IReadOnlyList<FriendContactRecord> friends = await _friendshipStore
            .ListFriendsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        IReadOnlyList<FriendRequestRecord> incoming = await _friendshipStore
            .ListIncomingFriendRequestsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        IReadOnlyList<FriendRequestRecord> outgoing = await _friendshipStore
            .ListOutgoingFriendRequestsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        IReadOnlyList<RoomInvitationRecord> invitations = await _invitationStore
            .ListPendingRoomInvitationsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);

        return new SyncContactsResult
        {
            Status = OpStatus.Ok,
            AllowStrangerMessages = allowStrangers,
            Friends = friends,
            IncomingRequests = incoming,
            OutgoingRequests = outgoing,
            RoomInvitations = invitations,
        };
    }

    /// <inheritdoc />
    public async Task<SendFriendRequestResult> SendFriendRequestAsync(
        RequestContext context,
        MemberId targetMemberId,
        string greeting,
        string source,
        CancellationToken ct = default)
    {
        if (targetMemberId.IsEmpty || targetMemberId == context.MemberId)
        {
            return new SendFriendRequestResult { Status = OpStatus.Invalid };
        }

        if (!ContactDomainPolicy.TryNormalizeRequestMetadata(
            greeting,
            source,
            out string normalizedGreeting,
            out string normalizedSource))
        {
            return new SendFriendRequestResult { Status = OpStatus.Invalid };
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new SendFriendRequestResult { Status = OpStatus.Forbidden };
        }

        MemberRecord? target = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, targetMemberId, ct)
            .ConfigureAwait(false);
        if (target is null)
        {
            return new SendFriendRequestResult { Status = OpStatus.NotFound };
        }

        if (target.Status != MemberStatus.Active)
        {
            return new SendFriendRequestResult { Status = OpStatus.Forbidden };
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        FriendRequestId candidateId = FriendRequestId.NewVersion7();

        (bool created, bool autoAccepted, bool alreadyFriends, FriendRequestId requestId) = await _friendshipStore
            .CreateOrAutoAcceptFriendRequestAsync(
                context.OrganizationId,
                candidateId,
                context.MemberId,
                targetMemberId,
                normalizedGreeting,
                normalizedSource,
                nowUtc,
                ct)
            .ConfigureAwait(false);

        if (alreadyFriends)
        {
            return new SendFriendRequestResult { Status = OpStatus.Conflict };
        }

        if (autoAccepted)
        {
            await _chatNotifier.PublishContactsChangedAsync(
                context.OrganizationId,
                context.MemberId,
                ContactsChangeKind.FriendRequestAccepted,
                targetMemberId.Value,
                ct).ConfigureAwait(false);
            await _chatNotifier.PublishContactsChangedAsync(
                context.OrganizationId,
                targetMemberId,
                ContactsChangeKind.FriendRequestAccepted,
                context.MemberId.Value,
                ct).ConfigureAwait(false);

            return new SendFriendRequestResult
            {
                Status = OpStatus.Ok,
                RequestId = requestId,
                AutoAccepted = true,
            };
        }

        if (!created)
        {
            return new SendFriendRequestResult { Status = OpStatus.Conflict };
        }

        await _chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            targetMemberId,
            ContactsChangeKind.FriendRequestReceived,
            requestId.Value,
            ct).ConfigureAwait(false);
        await _chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            context.MemberId,
            ContactsChangeKind.FriendRequestUpdated,
            requestId.Value,
            ct).ConfigureAwait(false);

        return new SendFriendRequestResult
        {
            Status = OpStatus.Ok,
            RequestId = requestId,
            AutoAccepted = false,
        };
    }

    /// <inheritdoc />
    public async Task<OpStatus> RespondFriendRequestAsync(
        RequestContext context,
        FriendRequestId requestId,
        bool accept,
        CancellationToken ct = default)
    {
        if (requestId.IsEmpty)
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

        DateTimeOffset nowUtc = _time.GetUtcNow();
        (bool updated, MemberId senderId) = await _friendshipStore
            .RespondFriendRequestAsync(context.OrganizationId, requestId, context.MemberId, accept, nowUtc, ct)
            .ConfigureAwait(false);

        if (!updated)
        {
            return OpStatus.NotFound;
        }

        ContactsChangeKind kind = accept ? ContactsChangeKind.FriendRequestAccepted : ContactsChangeKind.FriendRequestUpdated;
        await _chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            context.MemberId,
            kind,
            senderId.Value,
            ct).ConfigureAwait(false);
        await _chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            senderId,
            kind,
            context.MemberId.Value,
            ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> CancelFriendRequestAsync(
        RequestContext context,
        FriendRequestId requestId,
        CancellationToken ct = default)
    {
        if (requestId.IsEmpty)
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

        DateTimeOffset nowUtc = _time.GetUtcNow();
        (bool cancelled, MemberId recipientId) = await _friendshipStore
            .CancelFriendRequestAsync(context.OrganizationId, requestId, context.MemberId, nowUtc, ct)
            .ConfigureAwait(false);

        if (!cancelled)
        {
            return OpStatus.NotFound;
        }

        await _chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            context.MemberId,
            ContactsChangeKind.FriendRequestUpdated,
            requestId.Value,
            ct).ConfigureAwait(false);
        await _chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            recipientId,
            ContactsChangeKind.FriendRequestUpdated,
            requestId.Value,
            ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> RemoveFriendAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default)
    {
        if (peerMemberId.IsEmpty || peerMemberId == context.MemberId)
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

        bool removed = await _friendshipStore
            .RemoveFriendAsync(context.OrganizationId, context.MemberId, peerMemberId, ct)
            .ConfigureAwait(false);
        if (!removed)
        {
            return OpStatus.NotFound;
        }

        await _chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            context.MemberId,
            ContactsChangeKind.FriendRemoved,
            peerMemberId.Value,
            ct).ConfigureAwait(false);
        await _chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            peerMemberId,
            ContactsChangeKind.FriendRemoved,
            context.MemberId.Value,
            ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SendRoomInvitationAsync(
        RequestContext context,
        RoomId roomId,
        MemberId inviteeMemberId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || inviteeMemberId.IsEmpty || inviteeMemberId == context.MemberId)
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

        if (room.Kind == RoomKind.PrivateChannel && callerMembership is null)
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

        if (!RoomAuthorizer.CanAddMembers(context.Permissions, context.Role, room, callerMembership))
        {
            return OpStatus.Forbidden;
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

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Forbidden;
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        (bool updated, RoomId roomId, MemberId inviterId) = await _invitationStore
            .RespondRoomInvitationAsync(context.OrganizationId, invitationId, context.MemberId, accept, nowUtc, ct)
            .ConfigureAwait(false);

        if (!updated)
        {
            return OpStatus.NotFound;
        }

        if (accept)
        {
            RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
            if (room is null || room.ArchivedAt is not null)
            {
                return OpStatus.NotFound;
            }

            IReadOnlyList<MemberId> added = await _roomStore
                .AddRoomMembersAsync(context.OrganizationId, roomId, [context.MemberId], nowUtc, ct)
                .ConfigureAwait(false);

            for (int i = 0; i < added.Count; i++)
            {
                MemberId addedId = added[i];
                if (!room.AllowNewMemberHistory && _roomPreferenceStore is not null && room.LastSeq > 0)
                {
                    _ = await _roomPreferenceStore
                        .ClearRoomHistoryAsync(context.OrganizationId, roomId, addedId, room.LastSeq, ct)
                        .ConfigureAwait(false);
                }
            }

            await _realtimeGroups
                .AddMemberToRoomGroupAsync(context.OrganizationId, context.MemberId, roomId, ct)
                .ConfigureAwait(false);
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                roomId,
                RoomListChangeKind.Joined,
                metadataVersion: room.MetadataVersion,
                ct: ct).ConfigureAwait(false);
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

    /// <inheritdoc />
    public async Task<OpStatus> SetStrangerMessagingPrivacyAsync(
        RequestContext context,
        bool allowStrangerMessages,
        CancellationToken ct = default)
    {
        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Forbidden;
        }

        await _directMessagePolicyStore
            .SetAllowStrangerMessagesAsync(context.OrganizationId, context.MemberId, allowStrangerMessages, ct)
            .ConfigureAwait(false);

        await _chatNotifier.PublishContactsChangedAsync(
            context.OrganizationId,
            context.MemberId,
            ContactsChangeKind.PrivacyUpdated,
            context.MemberId.Value,
            ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }
}
