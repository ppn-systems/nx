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
    /// <summary>Opcode <c>0x2074</c>. Sets or replaces the caller's single reaction on a message.</summary>
    [PacketOpcode(ChatOpCode.SetReaction)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatMessagePost)]
    public ValueTask HandleSetReactionAsync(IPacketContext<SetReaction> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MessageId messageId = new(context.Packet.MessageId);
        string emoji = context.Packet.Emoji;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_chatService, roomId, messageId, emoji),
            static (rc, state, ct) => state._chatService.SetReactionAsync(rc, state.roomId, state.messageId, state.emoji, ct));
    }

    /// <summary>Opcode <c>0x2076</c>. Removes the caller's reaction from a message (idempotent).</summary>
    [PacketOpcode(ChatOpCode.RemoveReaction)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    public ValueTask HandleRemoveReactionAsync(IPacketContext<RemoveReaction> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MessageId messageId = new(context.Packet.MessageId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_chatService, roomId, messageId),
            static (rc, state, ct) => state._chatService.RemoveReactionAsync(rc, state.roomId, state.messageId, ct));
    }
}
