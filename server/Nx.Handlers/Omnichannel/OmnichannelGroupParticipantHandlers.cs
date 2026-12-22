// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>Handler for reading the participants of a group conversation.</summary>
[PacketHandler("Nx.OmnichannelGroupParticipants")]
public sealed class OmnichannelGroupParticipantHandlers
{
    private readonly IOmnichannelService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelGroupParticipantHandlers(IOmnichannelService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4080</c>. Returns the people who have written in a group conversation.</summary>
    [PacketOpcode(OmnichannelOpCode.GetGroupParticipants)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleGetGroupParticipantsAsync(IPacketContext<GetGroupParticipants> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, conversationId),
            static (rc, state, ct) => state._service.GetGroupParticipantsAsync(rc, state.conversationId, ct),
            static (GetGroupParticipantsReply reply, GroupParticipantsResult state) =>
            {
                reply.Status = state.Status;
                reply.ConversationId = state.ConversationId;
                reply.GroupMemberCount = state.GroupMemberCount;
                reply.Truncated = state.Truncated;
                reply.Participants = state.Status == OpStatus.Ok ? ToWire(state.Participants) : [];
            },
            static (reply, state) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.ConversationId = state.conversationId;
            });
    }

    private static GroupParticipantWire[] ToWire(IReadOnlyList<GroupParticipant> participants)
    {
        GroupParticipantWire[] wire = new GroupParticipantWire[participants.Count];
        for (int i = 0; i < wire.Length; i++)
        {
            GroupParticipant item = participants[i];
            wire[i] = new GroupParticipantWire
            {
                ProviderUserId = item.ProviderUserId,
                DisplayName = item.DisplayName,
                LastMessageAtUnixMs = item.LastMessageAt.ToUnixTimeMilliseconds(),
            };
        }

        return wire;
    }
}
