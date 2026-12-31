// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Polls.C2S;
using Nx.Contracts.Omnichannel.Polls.S2C;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>Handler for the polls of channel conversations.</summary>
[PacketHandler("Nx.OmnichannelPoll")]
public sealed class OmnichannelPollHandlers
{
    private readonly IChannelPollService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelPollHandlers(IChannelPollService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4110</c>. Queues one provider read of a poll.</summary>
    [PacketOpcode(OmnichannelOpCode.RefreshChannelPoll)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleRefreshChannelPollAsync(IPacketContext<RefreshChannelPoll> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        Guid messageId = context.Packet.MessageId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, conversationId, messageId),
            static (rc, state, ct) => state._service.RefreshAsync(rc, state.conversationId, state.messageId, ct),
            static (RefreshChannelPollReply reply, RefreshChannelPollResult state) =>
            {
                reply.Status = state.Status;
                reply.CommandId = state.CommandId;
                reply.Poll = OmnichannelWireMapper.ToPollWire(state.Poll);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }
}
