// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Messages;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles message edit and recall packets.</summary>
[PacketHandler("Nx.Chat.MessageActions")]
public sealed class ChatMessageActionHandlers
{
    private readonly IRoomMessageActionService _messageActions;
    private readonly ConnectionRegistry _registry;

    internal ChatMessageActionHandlers(IRoomMessageActionService messageActions, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(messageActions);
        ArgumentNullException.ThrowIfNull(registry);
        _messageActions = messageActions;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x2014</c>. Edits the caller's own message body. The body is never logged.</summary>
    [PacketOpcode(ChatOpCode.EditMessage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatMessageEditOwn)]
    public ValueTask HandleEditMessageAsync(IPacketContext<EditMessage> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MessageId messageId = new(context.Packet.MessageId);
        string body = context.Packet.Body;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_messageActions, roomId, messageId, body),
            static (rc, state, ct) => state._messageActions.EditMessageAsync(rc, state.roomId, state.messageId, state.body, ct));
    }

    /// <summary>Opcode <c>0x2016</c>. Recalls a message (tombstone; content erased).</summary>
    [PacketOpcode(ChatOpCode.RecallMessage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    public ValueTask HandleRecallMessageAsync(IPacketContext<RecallMessage> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MessageId messageId = new(context.Packet.MessageId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_messageActions, roomId, messageId),
            static (rc, state, ct) => state._messageActions.RecallMessageAsync(rc, state.roomId, state.messageId, ct));
    }
}
