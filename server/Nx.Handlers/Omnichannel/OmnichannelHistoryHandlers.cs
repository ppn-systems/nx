// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>Handler for loading older history of a conversation.</summary>
[PacketHandler("Nx.OmnichannelHistory")]
public sealed class OmnichannelHistoryHandlers
{
    private readonly IConversationHistoryService _history;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelHistoryHandlers(IConversationHistoryService history, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(registry);
        _history = history;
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
            (_history, conversationId, beforeSeq, limit),
            static (rc, state, ct) => state._history.LoadOlderAsync(rc, state.conversationId, state.beforeSeq, state.limit, ct),
            static (LoadOlderConversationHistoryReply reply, LoadOlderHistoryResult state) =>
            {
                reply.Status = state.Status;
                reply.State = state.State;
                reply.CommandId = state.CommandId;
                reply.Messages = state.Status == OpStatus.Ok
                    ? ConversationWireMapper.ToWire(state.Messages)
                    : [];
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }
}
