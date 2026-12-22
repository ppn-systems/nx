// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>Handler for loading older history of a conversation.</summary>
[PacketHandler("Nx.OmnichannelHistory")]
public sealed class OmnichannelHistoryHandlers
{
    private readonly IOmnichannelService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelHistoryHandlers(IOmnichannelService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4082</c>. Returns stored messages older than a sequence or queues one provider history fetch.</summary>
    [PacketOpcode(OmnichannelOpCode.LoadOlderConversationHistory)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleLoadOlderConversationHistoryAsync(IPacketContext<LoadOlderConversationHistory> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        LoadOlderConversationHistory packet = context.Packet;
        Guid conversationId = packet.ConversationId;
        long beforeSeq = packet.BeforeSeq;
        int limit = packet.Limit;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, conversationId, beforeSeq, limit),
            static (rc, state, ct) => state._service.LoadOlderHistoryAsync(rc, state.conversationId, state.beforeSeq, state.limit, ct),
            static (LoadOlderConversationHistoryReply reply, LoadOlderHistoryResult state) =>
            {
                reply.Status = state.Status;
                reply.ConversationId = state.ConversationId;
                reply.State = state.State;
                reply.CommandId = state.CommandId;
                reply.Messages = state.Status == OpStatus.Ok
                    ? OmnichannelWireMapper.ToWire(state.Messages)
                    : [];
            },
            static (reply, state) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.ConversationId = state.conversationId;
            });
    }
}
