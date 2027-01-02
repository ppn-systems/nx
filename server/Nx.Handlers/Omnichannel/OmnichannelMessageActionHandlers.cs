// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>Handlers for reacting to and recalling messages on omnichannel conversations.</summary>
[PacketHandler("Nx.OmnichannelMessageActions")]
public sealed class OmnichannelMessageActionHandlers
{
    private readonly IChannelMessageActionService _messageActions;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelMessageActionHandlers(IChannelMessageActionService messageActions, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(messageActions);
        ArgumentNullException.ThrowIfNull(registry);
        _messageActions = messageActions;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4064</c>. Reacts to a message.</summary>
    [PacketOpcode(OmnichannelOpCode.SetChannelMessageReaction)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleSetChannelMessageReactionAsync(IPacketContext<SetChannelMessageReaction> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        Guid messageId = context.Packet.MessageId;
        Reaction reaction = context.Packet.Reaction;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_messageActions, conversationId, messageId, reaction),
            static (rc, state, ct) => state._messageActions.SetChannelMessageReactionAsync(rc, state.conversationId, state.messageId, state.reaction, ct));
    }

    /// <summary>Opcode <c>0x4065</c>. Recalls an agent-sent message for both sides.</summary>
    [PacketOpcode(OmnichannelOpCode.RecallChannelMessage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleRecallChannelMessageAsync(IPacketContext<RecallChannelMessage> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        Guid messageId = context.Packet.MessageId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_messageActions, conversationId, messageId),
            static (rc, state, ct) => state._messageActions.RecallMessageAsync(rc, state.conversationId, state.messageId, ct));
    }
}
