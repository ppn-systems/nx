// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Contacts;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Contacts.C2S;
using Nx.Contracts.Chat.Contacts.S2C;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles intra-organization contact, friend-request, group-invitation, and stranger-privacy packets.</summary>
[PacketHandler("Nx.Chat.Contacts")]
public sealed class ChatContactHandlers
{
    private readonly IContactRelationshipService _contacts;
    private readonly ConnectionRegistry _registry;

    internal ChatContactHandlers(IContactRelationshipService contacts, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(contacts);
        ArgumentNullException.ThrowIfNull(registry);
        _contacts = contacts;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x2060</c>. Synchronizes intra-organization contacts, friend requests, group invitations, and privacy.</summary>
    [PacketOpcode(ChatOpCode.SyncContacts)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSyncContactsAsync(IPacketContext<SyncContacts> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<SyncContacts, SyncContactsReply, IContactRelationshipService, SyncContactsResult>(
            context,
            _registry,
            _contacts,
            static (rc, contacts, ct) => contacts.SyncContactsAsync(rc, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.AllowStrangerMessages = res.AllowStrangerMessages;
                reply.Friends = res.Status == OpStatus.Ok ? ChatWireMapper.ToWireFriends(res.Friends) : [];
                reply.IncomingRequests = res.Status == OpStatus.Ok ? ChatWireMapper.ToWireFriendRequests(res.IncomingRequests) : [];
                reply.OutgoingRequests = res.Status == OpStatus.Ok ? ChatWireMapper.ToWireFriendRequests(res.OutgoingRequests) : [];
                reply.RoomInvitations = res.Status == OpStatus.Ok ? ChatWireMapper.ToWireRoomInvitations(res.RoomInvitations) : [];
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.AllowStrangerMessages = true;
                reply.Friends = [];
                reply.IncomingRequests = [];
                reply.OutgoingRequests = [];
                reply.RoomInvitations = [];
            });
    }

    /// <summary>Opcode <c>0x2062</c>. Sends an intra-organization friend request or auto-accepts a reciprocal pending request.</summary>
    [PacketOpcode(ChatOpCode.SendFriendRequest)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSendFriendRequestAsync(IPacketContext<SendFriendRequest> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MemberId targetMemberId = new(context.Packet.TargetMemberId);
        string greeting = context.Packet.Greeting;
        string source = FriendRequestSourceNames.ToName(context.Packet.Source);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<SendFriendRequest, SendFriendRequestReply, (IContactRelationshipService Contacts, MemberId TargetMemberId, string Greeting, string Source), SendFriendRequestResult>(
            context,
            _registry,
            (_contacts, targetMemberId, greeting, source),
            static (rc, state, ct) => state.Contacts.SendFriendRequestAsync(rc, state.TargetMemberId, state.Greeting, state.Source, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.RequestId = res.RequestId.Value;
                reply.AutoAccepted = res.AutoAccepted;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.RequestId = Guid.Empty;
                reply.AutoAccepted = false;
            });
    }

    /// <summary>Opcode <c>0x2064</c>. Accepts or rejects an incoming friend request.</summary>
    [PacketOpcode(ChatOpCode.RespondFriendRequest)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleRespondFriendRequestAsync(IPacketContext<RespondFriendRequest> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        FriendRequestId requestId = new(context.Packet.RequestId);
        bool accept = context.Packet.Accept;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_contacts, requestId, accept),
            static (rc, state, ct) => state._contacts.RespondFriendRequestAsync(rc, state.requestId, state.accept, ct));
    }

    /// <summary>Opcode <c>0x2066</c>. Cancels an outgoing pending friend request.</summary>
    [PacketOpcode(ChatOpCode.CancelFriendRequest)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleCancelFriendRequestAsync(IPacketContext<CancelFriendRequest> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        FriendRequestId requestId = new(context.Packet.RequestId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_contacts, requestId),
            static (rc, state, ct) => state._contacts.CancelFriendRequestAsync(rc, state.requestId, ct));
    }

    /// <summary>Opcode <c>0x2068</c>. Removes an existing friend from the caller's contact list.</summary>
    [PacketOpcode(ChatOpCode.RemoveFriend)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleRemoveFriendAsync(IPacketContext<RemoveFriend> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MemberId peerMemberId = new(context.Packet.PeerMemberId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_contacts, peerMemberId),
            static (rc, state, ct) => state._contacts.RemoveFriendAsync(rc, state.peerMemberId, ct));
    }

    /// <summary>Opcode <c>0x206A</c>. Sends a group or channel invitation to a colleague.</summary>
    [PacketOpcode(ChatOpCode.SendRoomInvitation)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatRoomManageMembers)]
    public ValueTask HandleSendRoomInvitationAsync(IPacketContext<SendRoomInvitation> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MemberId inviteeMemberId = new(context.Packet.InviteeMemberId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_contacts, roomId, inviteeMemberId),
            static (rc, state, ct) => state._contacts.SendRoomInvitationAsync(rc, state.roomId, state.inviteeMemberId, ct));
    }

    /// <summary>Opcode <c>0x206C</c>. Accepts or declines a pending group or channel invitation.</summary>
    [PacketOpcode(ChatOpCode.RespondRoomInvitation)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleRespondRoomInvitationAsync(IPacketContext<RespondRoomInvitation> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomInvitationId invitationId = new(context.Packet.InvitationId);
        bool accept = context.Packet.Accept;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_contacts, invitationId, accept),
            static (rc, state, ct) => state._contacts.RespondRoomInvitationAsync(rc, state.invitationId, state.accept, ct));
    }

    /// <summary>Opcode <c>0x206E</c>. Updates whether non-friend colleagues may send direct messages to the caller.</summary>
    [PacketOpcode(ChatOpCode.SetStrangerMessagingPrivacy)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSetStrangerMessagingPrivacyAsync(IPacketContext<SetStrangerMessagingPrivacy> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        bool allowStrangerMessages = context.Packet.AllowStrangerMessages;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_contacts, allowStrangerMessages),
            static (rc, state, ct) => state._contacts.SetStrangerMessagingPrivacyAsync(rc, state.allowStrangerMessages, ct));
    }
}
