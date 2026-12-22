// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>
/// Application service managing intra-organization contacts, friend requests,
/// room-invitation delegation, and stranger direct-messaging privacy.
/// </summary>
public sealed class ContactRelationshipService : IContactRelationshipService
{
    private readonly IFriendshipStore _friendshipStore;
    private readonly IDirectMessagePolicyStore _directMessagePolicyStore;
    private readonly IRoomInvitationStore _invitationStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IRoomInvitationService _invitations;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="ContactRelationshipService"/>.</summary>
    public ContactRelationshipService(
        IFriendshipStore friendshipStore,
        IDirectMessagePolicyStore directMessagePolicyStore,
        IRoomInvitationStore invitationStore,
        IMemberDirectoryReader memberDirectory,
        IChatRealtimeNotifier chatNotifier,
        IRoomInvitationService invitations,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(friendshipStore);
        ArgumentNullException.ThrowIfNull(directMessagePolicyStore);
        ArgumentNullException.ThrowIfNull(invitationStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(invitations);
        ArgumentNullException.ThrowIfNull(time);

        _friendshipStore = friendshipStore;
        _directMessagePolicyStore = directMessagePolicyStore;
        _invitationStore = invitationStore;
        _memberDirectory = memberDirectory;
        _invitations = invitations;
        _chatNotifier = chatNotifier;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<SyncContactsResult> SyncContactsAsync(RequestContext context, CancellationToken ct = default)
    {
        if (!await this.IsActiveCallerAsync(context, ct).ConfigureAwait(false))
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
        if (!ContactDomainPolicy.IsValidPeer(context.MemberId, targetMemberId))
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

        if (!await this.IsActiveCallerAsync(context, ct).ConfigureAwait(false))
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

        await this.PublishToBothAsync(
            context.OrganizationId, targetMemberId, context.MemberId,
            ContactsChangeKind.FriendRequestReceived, ContactsChangeKind.FriendRequestUpdated, requestId.Value, requestId.Value, ct).ConfigureAwait(false);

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

        if (!await this.IsActiveCallerAsync(context, ct).ConfigureAwait(false))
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

        FriendRequestAction action = FriendRequestTransitions.ActionFor(accept);
        ContactsChangeKind kind = FriendRequestTransitions.TargetStatus(action) == FriendRequestStatus.Accepted
            ? ContactsChangeKind.FriendRequestAccepted
            : ContactsChangeKind.FriendRequestUpdated;
        await this.PublishToBothAsync(
            context.OrganizationId, context.MemberId, senderId,
            kind, kind, senderId.Value, context.MemberId.Value, ct).ConfigureAwait(false);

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

        if (!await this.IsActiveCallerAsync(context, ct).ConfigureAwait(false))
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

        await this.PublishToBothAsync(
            context.OrganizationId, context.MemberId, recipientId,
            ContactsChangeKind.FriendRequestUpdated, ContactsChangeKind.FriendRequestUpdated, requestId.Value, requestId.Value, ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> RemoveFriendAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default)
    {
        if (!ContactDomainPolicy.IsValidPeer(context.MemberId, peerMemberId))
        {
            return OpStatus.Invalid;
        }

        if (!await this.IsActiveCallerAsync(context, ct).ConfigureAwait(false))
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

        await this.PublishToBothAsync(
            context.OrganizationId, context.MemberId, peerMemberId,
            ContactsChangeKind.FriendRemoved, ContactsChangeKind.FriendRemoved, peerMemberId.Value, context.MemberId.Value, ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    /// <inheritdoc />
    public Task<OpStatus> SendRoomInvitationAsync(
        RequestContext context,
        RoomId roomId,
        MemberId inviteeMemberId,
        CancellationToken ct = default)
        => _invitations.SendRoomInvitationAsync(context, roomId, inviteeMemberId, ct);

    /// <inheritdoc />
    public Task<OpStatus> RespondRoomInvitationAsync(
        RequestContext context,
        RoomInvitationId invitationId,
        bool accept,
        CancellationToken ct = default)
        => _invitations.RespondRoomInvitationAsync(context, invitationId, accept, ct);

    /// <inheritdoc />
    public async Task<OpStatus> SetStrangerMessagingPrivacyAsync(
        RequestContext context,
        bool allowStrangerMessages,
        CancellationToken ct = default)
    {
        if (!await this.IsActiveCallerAsync(context, ct).ConfigureAwait(false))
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

    private async Task<bool> IsActiveCallerAsync(RequestContext context, CancellationToken ct)
    {
        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        return caller is not null;
    }

    private async Task PublishToBothAsync(
        OrganizationId organizationId,
        MemberId first,
        MemberId second,
        ContactsChangeKind firstKind,
        ContactsChangeKind secondKind,
        Guid firstSubject,
        Guid secondSubject,
        CancellationToken ct)
    {
        await _chatNotifier.PublishContactsChangedAsync(organizationId, first, firstKind, firstSubject, ct).ConfigureAwait(false);
        await _chatNotifier.PublishContactsChangedAsync(organizationId, second, secondKind, secondSubject, ct).ConfigureAwait(false);
    }
}
