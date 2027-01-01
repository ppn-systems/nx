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

/// <summary>Handles message reaction packets.</summary>
[PacketHandler("Nx.Chat.Reactions")]
public sealed class ChatReactionHandlers
{
    private readonly IRoomReactionService _reactions;
    private readonly ConnectionRegistry _registry;

    internal ChatReactionHandlers(IRoomReactionService reactions, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(reactions);
        ArgumentNullException.ThrowIfNull(registry);
        _reactions = reactions;
        _registry = registry;
    }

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
            (_reactions, roomId, messageId, emoji),
            static (rc, state, ct) => state._reactions.SetReactionAsync(rc, state.roomId, state.messageId, state.emoji, ct));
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
            (_reactions, roomId, messageId),
            static (rc, state, ct) => state._reactions.RemoveReactionAsync(rc, state.roomId, state.messageId, ct));
    }
}
