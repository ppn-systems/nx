// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat;

/// <summary>
/// Organization-isolated persistence port for personal contacts and friend requests.
/// </summary>
public interface IFriendshipStore
{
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
}
