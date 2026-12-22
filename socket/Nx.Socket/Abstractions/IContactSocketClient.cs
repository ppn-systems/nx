// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Chat;

namespace Nx.Socket.Abstractions;

/// <summary>
/// Segregated client socket port for intra-organization contacts, friend requests,
/// group invitations, and stranger direct-messaging privacy.
/// </summary>
public interface IContactSocketClient
{
    /// <summary>Synchronizes contacts, friend requests, group invitations, and stranger-messaging privacy.</summary>
    Task<SyncContactsOutcome> SyncContactsAsync(CancellationToken ct = default);

    /// <summary>Sends an intra-organization friend request or auto-accepts a reciprocal pending request.</summary>
    Task<SendFriendRequestOutcome> SendFriendRequestAsync(
        Guid targetMemberId,
        string greeting = "",
        string source = "",
        CancellationToken ct = default);

    /// <summary>Accepts or rejects a pending incoming friend request.</summary>
    Task<OpStatus> RespondFriendRequestAsync(Guid requestId, bool accept, CancellationToken ct = default);

    /// <summary>Cancels a pending outgoing friend request.</summary>
    Task<OpStatus> CancelFriendRequestAsync(Guid requestId, CancellationToken ct = default);

    /// <summary>Removes an existing friend from the caller's contact list.</summary>
    Task<OpStatus> RemoveFriendAsync(Guid peerMemberId, CancellationToken ct = default);

    /// <summary>Invites a colleague to join a group or channel.</summary>
    Task<OpStatus> SendRoomInvitationAsync(Guid roomId, Guid inviteeMemberId, CancellationToken ct = default);

    /// <summary>Accepts or declines a pending group or channel invitation.</summary>
    Task<OpStatus> RespondRoomInvitationAsync(Guid invitationId, bool accept, CancellationToken ct = default);

    /// <summary>Updates whether non-friend colleagues may send direct messages to the caller.</summary>
    Task<OpStatus> SetStrangerMessagingPrivacyAsync(bool allowStrangerMessages, CancellationToken ct = default);

    /// <summary>Subscribes to unsolicited contacts, request, invitation, or privacy change pushes.</summary>
    IDisposable SubscribeContactsChanged(Action<ContactsChangedPush> handler);
}
