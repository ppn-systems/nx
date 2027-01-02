// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Contacts.C2S;
using Nx.Contracts.Chat.Contacts.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;

namespace Nx.Socket.Chat.Contacts;

/// <summary>Friends, friend requests and room invitations.</summary>
internal sealed class ContactSocketClient : IContactSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ContactSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<SyncContactsOutcome> SyncContactsAsync(CancellationToken ct = default)
        => _channel.RequestPooledAsync<SyncContacts, SyncContactsReply, SyncContactsOutcome>(
            static _ => { },
            static reply => new SyncContactsOutcome(
                reply.Status,
                reply.AllowStrangerMessages,
                MapFriendContacts(reply.Friends),
                MapFriendRequests(reply.IncomingRequests),
                MapFriendRequests(reply.OutgoingRequests),
                MapRoomInvitations(reply.RoomInvitations)),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public Task<SendFriendRequestOutcome> SendFriendRequestAsync(
        Guid targetMemberId,
        string greeting = "",
        string source = "",
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<SendFriendRequest, SendFriendRequestReply, SendFriendRequestOutcome>(
            packet =>
            {
                packet.TargetMemberId = targetMemberId;
                packet.Greeting = greeting ?? string.Empty;
                packet.Source = FriendRequestSourceNames.Parse(source);
            },
            static reply => new SendFriendRequestOutcome(reply.Status, reply.RequestId, reply.AutoAccepted),
            ct,
            RequestRetryMode.None);

    /// <inheritdoc />
    public Task<OpStatus> RespondFriendRequestAsync(Guid requestId, bool accept, CancellationToken ct = default)
        => _channel.SendMutationAsync<RespondFriendRequest>(
            p =>
            {
                p.RequestId = requestId;
                p.Accept = accept;
            },
            ct);

    /// <inheritdoc />
    public Task<OpStatus> CancelFriendRequestAsync(Guid requestId, CancellationToken ct = default)
        => _channel.SendMutationAsync<CancelFriendRequest>(p => p.RequestId = requestId, ct);

    /// <inheritdoc />
    public Task<OpStatus> RemoveFriendAsync(Guid peerMemberId, CancellationToken ct = default)
        => _channel.SendMutationAsync<RemoveFriend>(p => p.PeerMemberId = peerMemberId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SendRoomInvitationAsync(Guid roomId, Guid inviteeMemberId, CancellationToken ct = default)
        => _channel.SendMutationAsync<SendRoomInvitation>(
            p =>
            {
                p.RoomId = roomId;
                p.InviteeMemberId = inviteeMemberId;
            },
            ct);

    /// <inheritdoc />
    public Task<OpStatus> RespondRoomInvitationAsync(Guid invitationId, bool accept, CancellationToken ct = default)
        => _channel.SendMutationAsync<RespondRoomInvitation>(
            p =>
            {
                p.InvitationId = invitationId;
                p.Accept = accept;
            },
            ct);

    /// <inheritdoc />
    public Task<OpStatus> SetStrangerMessagingPrivacyAsync(bool allowStrangerMessages, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetStrangerMessagingPrivacy>(p => p.AllowStrangerMessages = allowStrangerMessages, ct);

    /// <inheritdoc />
    public IDisposable SubscribeContactsChanged(Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return _channel.Subscribe<ContactsChangedEvent>(_ => handler());
    }

    private static FriendContactSnapshot[] MapFriendContacts(FriendContactWire[]? wires)
        => wires is null
            ? []
            : [.. wires.Select(static w => new FriendContactSnapshot(w.MemberId, w.DisplayName ?? string.Empty, w.Email ?? string.Empty, w.AvatarObjectId))];

    private static FriendRequestSnapshot[] MapFriendRequests(FriendRequestWire[]? wires)
        => wires is null
            ? []
            : [.. wires.Select(static w => new FriendRequestSnapshot(
                w.RequestId,
                w.PeerMemberId,
                w.PeerDisplayName ?? string.Empty,
                w.PeerEmail ?? string.Empty,
                w.PeerAvatarObjectId,
                w.Greeting ?? string.Empty,
                FriendRequestSourceNames.ToName(w.Source),
                w.CreatedAtUnixMs))];

    private static RoomInvitationSnapshot[] MapRoomInvitations(RoomInvitationWire[]? wires)
        => wires is null
            ? []
            : [.. wires.Select(static w => new RoomInvitationSnapshot(
                w.InvitationId,
                w.RoomId,
                w.RoomName ?? string.Empty,
                w.MemberCount,
                w.InviterMemberId,
                w.InviterDisplayName ?? string.Empty,
                w.CreatedAtUnixMs))];
}
