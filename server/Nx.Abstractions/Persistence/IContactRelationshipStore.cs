// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Organization-isolated persistence port for personal contacts, friend requests,
/// group invitations, and stranger direct-messaging privacy preferences.
/// </summary>
public interface IContactRelationshipStore
{
    /// <summary>Returns whether <paramref name="memberId"/> accepts 1-1 direct messages from non-friend colleagues.</summary>
    Task<bool> GetAllowStrangerMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>Updates whether <paramref name="memberId"/> accepts 1-1 direct messages from non-friend colleagues.</summary>
    Task SetAllowStrangerMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool allowStrangerMessages,
        CancellationToken ct = default);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="senderId"/> may send a 1-1 direct message to
    /// <paramref name="recipientId"/> (either they are friends or the recipient allows stranger messages).
    /// </summary>
    Task<bool> CanSendDirectMessageAsync(
        OrganizationId organizationId,
        MemberId senderId,
        MemberId recipientId,
        CancellationToken ct = default);

    /// <summary>Returns <see langword="true"/> when the two members are accepted friends within the organization.</summary>
    Task<bool> AreFriendsAsync(
        OrganizationId organizationId,
        MemberId memberA,
        MemberId memberB,
        CancellationToken ct = default);

    /// <summary>Lists all accepted friends of <paramref name="memberId"/> within <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<FriendContactRecord>> ListFriendsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>Lists pending friend requests received by <paramref name="memberId"/>.</summary>
    Task<IReadOnlyList<FriendRequestRecord>> ListIncomingFriendRequestsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>Lists pending friend requests sent by <paramref name="memberId"/>.</summary>
    Task<IReadOnlyList<FriendRequestRecord>> ListOutgoingFriendRequestsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Creates a pending friend request, or automatically accepts a reciprocal pending request
    /// from <paramref name="recipientId"/> to <paramref name="senderId"/>.
    /// </summary>
    Task<(bool Created, bool AutoAccepted, bool AlreadyFriends, FriendRequestId RequestId)> CreateOrAutoAcceptFriendRequestAsync(
        OrganizationId organizationId,
        FriendRequestId candidateRequestId,
        MemberId senderId,
        MemberId recipientId,
        string greeting,
        string source,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Accepts or rejects a pending incoming friend request addressed to <paramref name="recipientId"/>.
    /// Returns the sender identifier when updated.
    /// </summary>
    Task<(bool Updated, MemberId SenderId)> RespondFriendRequestAsync(
        OrganizationId organizationId,
        FriendRequestId requestId,
        MemberId recipientId,
        bool accept,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Cancels a pending outgoing friend request created by <paramref name="senderId"/>.
    /// Returns the recipient identifier when cancelled.
    /// </summary>
    Task<(bool Cancelled, MemberId RecipientId)> CancelFriendRequestAsync(
        OrganizationId organizationId,
        FriendRequestId requestId,
        MemberId senderId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Removes an existing friendship between <paramref name="memberId"/> and <paramref name="peerMemberId"/>.</summary>
    Task<bool> RemoveFriendAsync(
        OrganizationId organizationId,
        MemberId memberId,
        MemberId peerMemberId,
        CancellationToken ct = default);

    /// <summary>Lists pending group or channel invitations addressed to <paramref name="inviteeId"/>.</summary>
    Task<IReadOnlyList<RoomInvitationRecord>> ListPendingRoomInvitationsAsync(
        OrganizationId organizationId,
        MemberId inviteeId,
        CancellationToken ct = default);

    /// <summary>Creates a pending group or channel invitation for <paramref name="inviteeId"/>.</summary>
    Task<(bool Created, RoomInvitationId InvitationId)> CreateRoomInvitationAsync(
        OrganizationId organizationId,
        RoomInvitationId candidateInvitationId,
        RoomId roomId,
        MemberId inviterId,
        MemberId inviteeId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Accepts or declines a pending group or channel invitation addressed to <paramref name="inviteeId"/>.
    /// </summary>
    Task<(bool Updated, RoomId RoomId, MemberId InviterId)> RespondRoomInvitationAsync(
        OrganizationId organizationId,
        RoomInvitationId invitationId,
        MemberId inviteeId,
        bool accept,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
