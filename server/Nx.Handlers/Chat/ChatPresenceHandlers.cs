// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Rooms;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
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
    public ValueTask HandleGetRoomReadStatesAsync(IPacketContext<GetRoomReadStates> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid roomGuid = context.Packet.RoomId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<GetRoomReadStates, GetRoomReadStatesReply, (IRoomPresenceService Presence, Guid RoomGuid), (OpStatus Status, RoomReadStates States, Guid RoomGuid)>(
            context,
            _registry,
            (_presence, roomGuid),
            static async (rc, state, ct) =>
            {
                (OpStatus status, RoomReadStates states) = await state.Presence
                    .GetRoomReadStatesAsync(rc, new RoomId(state.RoomGuid), ct)
                    .ConfigureAwait(false);
                return (status, states, state.RoomGuid);
            },
            static (reply, res) => FillReadStatesReply(reply, res.Status, res.RoomGuid, res.States),
            static (reply, state) => FillReadStatesReply(reply, OpStatus.Unauthorized, state.RoomGuid, default));
    }

    private static void FillReadStatesReply(GetRoomReadStatesReply reply, OpStatus status, Guid roomId, RoomReadStates states)
    {
        reply.Status = status;
        reply.RoomId = roomId;
        reply.ReceiptsEnabled = states.ReceiptsEnabled;
        reply.IsAggregate = states.IsAggregate;
        reply.MemberIds = states.MemberIds is null ? [] : [.. states.MemberIds.Select(static m => m.Value)];
        reply.ReadSeqs = states.ReadSeqs is null ? [] : [.. states.ReadSeqs];
    }
}
