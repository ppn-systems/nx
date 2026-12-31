// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Contacts;

/// <summary>
/// Segregated application service managing intra-organization contacts, friend requests,
/// group invitations, and stranger direct-messaging privacy.
/// </summary>
public interface IContactRelationshipService
{
    /// <summary>Synchronizes the caller's contacts, friend requests, group invitations, and privacy flag.</summary>
    Task<SyncContactsResult> SyncContactsAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Sends an intra-organization friend request or auto-accepts a reciprocal pending request.</summary>
    Task<SendFriendRequestResult> SendFriendRequestAsync(
        RequestContext context,
        MemberId targetMemberId,
        string greeting,
        string source,
        CancellationToken ct = default);

    /// <summary>Accepts or rejects a pending incoming friend request.</summary>
    Task<OpStatus> RespondFriendRequestAsync(
        RequestContext context,
        FriendRequestId requestId,
        bool accept,
        CancellationToken ct = default);

    /// <summary>Cancels a pending outgoing friend request.</summary>
    Task<OpStatus> CancelFriendRequestAsync(
        RequestContext context,
        FriendRequestId requestId,
        CancellationToken ct = default);

    /// <summary>Removes an existing friend from the caller's contact list.</summary>
    Task<OpStatus> RemoveFriendAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default);

    /// <summary>Sends a group or channel invitation to an organization colleague.</summary>
    Task<OpStatus> SendRoomInvitationAsync(
        RequestContext context,
        RoomId roomId,
        MemberId inviteeMemberId,
        CancellationToken ct = default);

    /// <summary>Accepts or declines a pending group or channel invitation.</summary>
    Task<OpStatus> RespondRoomInvitationAsync(
        RequestContext context,
        RoomInvitationId invitationId,
        bool accept,
        CancellationToken ct = default);

    /// <summary>Updates whether non-friend colleagues may send 1-1 direct messages to the caller.</summary>
    Task<OpStatus> SetStrangerMessagingPrivacyAsync(
        RequestContext context,
        bool allowStrangerMessages,
        CancellationToken ct = default);
}
