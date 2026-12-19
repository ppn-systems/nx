// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.C2S;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;

namespace Nx.Handlers.Chat;

public sealed partial class ChatHandlers
{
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
            (_chatService, roomId, messageId, body),
            static (rc, state, ct) => state._chatService.EditMessageAsync(rc, state.roomId, state.messageId, state.body, ct));
    }

    /// <summary>Opcode <c>0x2016</c>. Recalls a message (tombstone; content erased).</summary>
    [PacketOpcode(ChatOpCode.RecallMessage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatMessageDeleteOwn)]
    public ValueTask HandleRecallMessageAsync(IPacketContext<RecallMessage> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MessageId messageId = new(context.Packet.MessageId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_chatService, roomId, messageId),
            static (rc, state, ct) => state._chatService.RecallMessageAsync(rc, state.roomId, state.messageId, ct));
    }
}
