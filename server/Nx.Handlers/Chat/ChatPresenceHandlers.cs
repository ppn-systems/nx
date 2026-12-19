// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.C2S;
using Nx.Contracts.Chat.S2C;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles typing and read-state packets.</summary>
[PacketHandler("Nx.Chat.Presence")]
public sealed class ChatPresenceHandlers
{
    private readonly IRoomPresenceService _presence;
    private readonly ConnectionRegistry _registry;

    internal ChatPresenceHandlers(IRoomPresenceService presence, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(presence);
        ArgumentNullException.ThrowIfNull(registry);
        _presence = presence;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x2080</c>. Announces that the caller started or stopped typing in a room (ephemeral).</summary>
    [PacketOpcode(ChatOpCode.SetTyping)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 5)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSetTypingAsync(IPacketContext<SetTyping> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        bool isTyping = context.Packet.IsTyping;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_presence, roomId, isTyping),
            static (rc, state, ct) => state._presence.SetTypingAsync(
                rc,
                state.roomId,
                state.isTyping,
                rc.ConnectionKey == 0 ? null : rc.ConnectionKey,
                ct));
    }

    /// <summary>Opcode <c>0x2082</c>. Loads the other members' read positions for a room.</summary>
    [PacketOpcode(ChatOpCode.GetRoomReadStates)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleGetRoomReadStatesAsync(IPacketContext<GetRoomReadStates> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        Guid roomGuid = context.Packet.RoomId;

        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await SendGetRoomReadStatesReplyAsync(sender, OpStatus.Unauthorized, roomGuid, default, ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, RoomReadStates states) = await _presence
            .GetRoomReadStatesAsync(rc, new RoomId(roomGuid), ct)
            .ConfigureAwait(false);
        await SendGetRoomReadStatesReplyAsync(sender, status, roomGuid, states, ct).ConfigureAwait(false);
    }

    private static ValueTask SendGetRoomReadStatesReplyAsync(
        IPacketSender sender,
        OpStatus status,
        Guid roomId,
        RoomReadStates states,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<GetRoomReadStatesReply, (OpStatus Status, Guid RoomId, RoomReadStates States)>(
            sender,
            (status, roomId, states),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.RoomId = state.RoomId;
                reply.ReceiptsEnabled = state.States.ReceiptsEnabled;
                reply.IsAggregate = state.States.IsAggregate;
                reply.MemberIds = state.States.MemberIds is null ? [] : [.. state.States.MemberIds.Select(static m => m.Value)];
                reply.ReadSeqs = state.States.ReadSeqs is null ? [] : [.. state.States.ReadSeqs];
            },
            ct);
}
