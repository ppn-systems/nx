// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel.Friends;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.FriendRequests.C2S;
using Nx.Contracts.Omnichannel.FriendRequests.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>Handler for the friend requests a channel account received.</summary>
[PacketHandler("Nx.OmnichannelFriendInvite")]
public sealed class OmnichannelFriendInviteHandlers
{
    private readonly IChannelFriendInviteService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelFriendInviteHandlers(IChannelFriendInviteService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4076</c>. Queues one answer of one received friend request.</summary>
    [PacketOpcode(OmnichannelOpCode.AnswerChannelFriendInvite)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleAnswerChannelFriendInviteAsync(IPacketContext<AnswerChannelFriendInvite> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        (Guid conversationId, Guid messageId, ChannelFriendInviteAnswer answer) = (context.Packet.ConversationId, context.Packet.MessageId, context.Packet.Answer);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, conversationId, messageId, answer),
            static (rc, state, ct) => state._service.AnswerAsync(rc, state.conversationId, state.messageId, state.answer, ct),
            static (AnswerChannelFriendInviteReply reply, ChannelFriendAnswerResult state) =>
            {
                reply.Status = state.Status;
                reply.Refusal = state.Refusal;
                reply.Invite = ConversationWireMapper.ToInviteWire(state.Invite);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }
}
