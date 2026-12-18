// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>Handlers for recalling messages, reacting to messages and signalling typing on omnichannel conversations.</summary>
[PacketHandler("Nx.OmnichannelMessageActions")]
public sealed class OmnichannelMessageActionHandlers
{
    private readonly IOmnichannelService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelMessageActionHandlers(IOmnichannelService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4062</c>. Recalls an outbound message sent from Nx.</summary>
    [PacketOpcode(OmnichannelOpCode.RecallMessage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleRecallMessageAsync(IPacketContext<RecallMessage> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        Guid messageId = context.Packet.MessageId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, conversationId, messageId),
            static (rc, state, ct) => state._service.RecallMessageAsync(rc, state.conversationId, state.messageId, ct));
    }

    /// <summary>Opcode <c>0x4064</c>. Reacts to a message.</summary>
    [PacketOpcode(OmnichannelOpCode.ReactMessage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleReactMessageAsync(IPacketContext<ReactMessage> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        Guid messageId = context.Packet.MessageId;
        Reaction reaction = context.Packet.Reaction;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, conversationId, messageId, reaction),
            static (rc, state, ct) => state._service.ReactMessageAsync(rc, state.conversationId, state.messageId, state.reaction, ct));
    }

    /// <summary>Opcode <c>0x4066</c>. Signals that the agent is typing.</summary>
    [PacketOpcode(OmnichannelOpCode.SendTyping)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleSendTypingAsync(IPacketContext<SendTyping> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, conversationId),
            static (rc, state, ct) => state._service.SendTypingAsync(rc, state.conversationId, ct));
    }
}
