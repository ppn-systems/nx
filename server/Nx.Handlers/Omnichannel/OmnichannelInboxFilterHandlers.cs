// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles the packets of the filtered inbox (`0x40E0–0x40E3`). Both have a typed reply and carry no
/// <c>[RequirePermission]</c>: the service enforces the node and replies with the typed packet carrying <c>Forbidden</c>.
/// </summary>
[PacketHandler("Nx.Omnichannel.InboxFilters")]
public sealed class OmnichannelInboxFilterHandlers
{
    private readonly IInboxFilterService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelInboxFilterHandlers(IInboxFilterService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x40E0</c>. Reads a filtered page of conversations.</summary>
    [PacketOpcode(OmnichannelOpCode.ListInboxConversations)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleListAsync(IPacketContext<ListInboxConversations> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ListInboxConversations packet = context.Packet;
        (bool NotAnswered, bool Unread, InboxPhoneFilter Phone, Guid Assignee, bool Unassigned, Guid[] Tags, Guid[] Accounts,
            long From, long To, Guid Stage, Guid AfterConversation, long AfterPosition, int Limit) asked =
            (packet.NotAnswered, packet.Unread, packet.Phone, packet.AssigneeMemberId, packet.Unassigned, ConversationWireMapper.CopyIds(packet.TagIds), ConversationWireMapper.CopyIds(packet.ChannelAccountIds),
                packet.LastMessageFromUnixMs, packet.LastMessageToUnixMs, packet.StageId, packet.AfterConversationId, packet.AfterPosition, packet.Limit);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, asked),
            static (rc, state, ct) => state._service.ListAsync(rc, Read(state.asked), ct),
            static (ListInboxConversationsReply reply, InboxListResult state) =>
            {
                reply.Status = state.Status;
                reply.Conversations = state.Status == OpStatus.Ok ? ConversationWireMapper.ToWire(state.Conversations) : [];
                reply.NextConversationId = state.NextConversationId;
                reply.NextPosition = state.NextPosition;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40E2</c>. Reads the counts of the filter bar.</summary>
    [PacketOpcode(OmnichannelOpCode.GetInboxCounts)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleCountsAsync(IPacketContext<GetInboxCounts> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid[] accounts = ConversationWireMapper.CopyIds(context.Packet.ChannelAccountIds);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, accounts),
            static (rc, state, ct) => state._service.CountAsync(rc, state.accounts, ct),
            static (GetInboxCountsReply reply, InboxCountsResult state) =>
            {
                reply.Status = state.Status;
                reply.NotAnswered = state.Counts?.NotAnswered ?? 0;
                reply.Unread = state.Counts?.Unread ?? 0;
                reply.Unassigned = state.Counts?.Unassigned ?? 0;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    private static InboxListRequest Read(
        (bool NotAnswered, bool Unread, InboxPhoneFilter Phone, Guid Assignee, bool Unassigned, Guid[] Tags, Guid[] Accounts,
            long From, long To, Guid Stage, Guid AfterConversation, long AfterPosition, int Limit) asked)
        => new(asked.NotAnswered, asked.Unread, asked.Phone, asked.Assignee, asked.Unassigned, asked.Tags, asked.Accounts,
            asked.From, asked.To, asked.Stage, asked.AfterConversation, asked.AfterPosition, asked.Limit);
}
