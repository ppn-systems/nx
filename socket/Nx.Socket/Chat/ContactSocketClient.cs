// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Contacts.C2S;
using Nx.Contracts.Chat.Contacts.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;

namespace Nx.Socket.Chat;

/// <summary>Friends, friend requests and room invitations.</summary>
internal sealed class ContactSocketClient : IContactSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ContactSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public async Task<SyncContactsOutcome> SyncContactsAsync(CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<SyncContacts> lease = PacketFactory<SyncContacts>.Acquire();
        using SyncContactsReply reply = await _channel
            .RequestAsync<SyncContactsReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        FriendContactSnapshot[] friends = MapFriendContacts(reply.Friends);
        FriendRequestSnapshot[] incoming = MapFriendRequests(reply.IncomingRequests);
        FriendRequestSnapshot[] outgoing = MapFriendRequests(reply.OutgoingRequests);
        RoomInvitationSnapshot[] invitations = MapRoomInvitations(reply.RoomInvitations);

        return new SyncContactsOutcome(
            reply.Status,
            reply.AllowStrangerMessages,
            friends,
            incoming,
            outgoing,
            invitations);
    }

    /// <inheritdoc />
    public async Task<SendFriendRequestOutcome> SendFriendRequestAsync(
        Guid targetMemberId,
        string greeting = "",
        string source = "",
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<SendFriendRequest> lease = PacketFactory<SendFriendRequest>.Acquire();
        lease.Value.TargetMemberId = targetMemberId;
        lease.Value.Greeting = greeting ?? string.Empty;
        lease.Value.Source = FriendRequestSourceNames.Parse(source);

        using SendFriendRequestReply reply = await _channel
            .RequestAsync<SendFriendRequestReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return new SendFriendRequestOutcome(reply.Status, reply.RequestId, reply.AutoAccepted);
    }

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
    public IDisposable SubscribeContactsChanged(Action<ContactsChangedPush> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return _channel.Subscribe<ContactsChangedEvent>(
            packet => handler(new ContactsChangedPush(packet.ChangeKind, packet.SubjectId)));
    }

    private static FriendContactSnapshot[] MapFriendContacts(FriendContactWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        FriendContactSnapshot[] result = new FriendContactSnapshot[wires.Length];
        for (int i = 0; i < result.Length; i++)
        {
            FriendContactWire w = wires[i];
            result[i] = new FriendContactSnapshot(
                w.MemberId,
                w.DisplayName ?? string.Empty,
                w.Email ?? string.Empty,
                w.AvatarObjectId,
                w.FriendedAtUnixMs);
        }

        return result;
    }

    private static FriendRequestSnapshot[] MapFriendRequests(FriendRequestWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        FriendRequestSnapshot[] result = new FriendRequestSnapshot[wires.Length];
        for (int i = 0; i < result.Length; i++)
        {
            FriendRequestWire w = wires[i];
            result[i] = new FriendRequestSnapshot(
                w.RequestId,
                w.PeerMemberId,
                w.PeerDisplayName ?? string.Empty,
                w.PeerEmail ?? string.Empty,
                w.PeerAvatarObjectId,
                w.Greeting ?? string.Empty,
                FriendRequestSourceNames.ToName(w.Source),
                w.CreatedAtUnixMs);
        }

        return result;
    }

    private static RoomInvitationSnapshot[] MapRoomInvitations(RoomInvitationWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        RoomInvitationSnapshot[] result = new RoomInvitationSnapshot[wires.Length];
        for (int i = 0; i < result.Length; i++)
        {
            RoomInvitationWire w = wires[i];
            result[i] = new RoomInvitationSnapshot(
                w.InvitationId,
                w.RoomId,
                w.RoomName ?? string.Empty,
                w.RoomAvatarObjectId,
                w.MemberCount,
                w.InviterMemberId,
                w.InviterDisplayName ?? string.Empty,
                w.CreatedAtUnixMs);
        }

        return result;
    }
}
