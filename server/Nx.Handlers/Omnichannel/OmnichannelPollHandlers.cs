// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel.Polls;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Polls.C2S;
using Nx.Contracts.Omnichannel.Polls.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>Handler for the polls of channel conversations.</summary>
[PacketHandler("Nx.OmnichannelPoll")]
public sealed class OmnichannelPollHandlers
{
    private readonly IChannelPollService _service;
    private readonly IChannelPollActionService _actions;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelPollHandlers(IChannelPollService service, IChannelPollActionService actions, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(actions);
        _actions = actions;
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4110</c>. Queues one provider read of a poll.</summary>
    [PacketOpcode(OmnichannelOpCode.RefreshChannelPoll)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleRefreshChannelPollAsync(IPacketContext<RefreshChannelPoll> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        Guid messageId = context.Packet.MessageId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, conversationId, messageId),
            static (rc, state, ct) => state._service.RefreshAsync(rc, state.conversationId, state.messageId, ct),
            static (RefreshChannelPollReply reply, RefreshChannelPollResult state) =>
            {
                reply.Status = state.Status;
                reply.CommandId = state.CommandId;
                reply.Poll = ConversationWireMapper.ToPollWire(state.Poll);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4112</c>. Queues one vote.</summary>
    [PacketOpcode(OmnichannelOpCode.VoteChannelPoll)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleVoteChannelPollAsync(IPacketContext<VoteChannelPoll> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        (Guid request, Guid conversationId, Guid messageId, int version) = (context.Packet.ClientRequestId, context.Packet.ConversationId, context.Packet.MessageId, context.Packet.Version);
        int[] positions = CopyPositions(context.Packet.Positions);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_actions, request, conversationId, messageId, version, positions),
            static (rc, state, ct) => state._actions.VoteAsync(rc, state.request, state.conversationId, state.messageId, state.version, state.positions, ct),
            static (VoteChannelPollReply reply, VoteChannelPollResult state) =>
            {
                reply.Status = state.Status;
                reply.Poll = ConversationWireMapper.ToPollWire(state.Poll);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4114</c>. Queues the creation of one poll.</summary>
    [PacketOpcode(OmnichannelOpCode.CreateChannelPoll)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleCreateChannelPollAsync(IPacketContext<CreateChannelPoll> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        (Guid request, Guid conversationId, string question, bool multiple, bool anonymous) = (context.Packet.ClientRequestId, context.Packet.ConversationId, context.Packet.Question, context.Packet.Multiple, context.Packet.Anonymous);
        string[] options = CopyOptions(context.Packet.Options);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_actions, request, conversationId, question, options, multiple, anonymous),
            static (rc, state, ct) => state._actions.CreateAsync(rc, state.request, state.conversationId, state.question, state.options, state.multiple, state.anonymous, ct),
            static (CreateChannelPollReply reply, OpStatus status) => reply.Status = status,
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4116</c>. Queues the end of one poll.</summary>
    [PacketOpcode(OmnichannelOpCode.EndChannelPoll)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleEndChannelPollAsync(IPacketContext<EndChannelPoll> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        (Guid request, Guid conversationId, Guid messageId) = (context.Packet.ClientRequestId, context.Packet.ConversationId, context.Packet.MessageId);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_actions, request, conversationId, messageId),
            static (rc, state, ct) => state._actions.EndAsync(rc, state.request, state.conversationId, state.messageId, ct),
            static (EndChannelPollReply reply, OpStatus status) => reply.Status = status,
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4118</c>. Answers where an act of the caller stands.</summary>
    [PacketOpcode(OmnichannelOpCode.GetChannelPollAction)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleGetChannelPollActionAsync(IPacketContext<GetChannelPollAction> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid request = context.Packet.ClientRequestId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_actions, request),
            static (rc, state, ct) => state._actions.GetAsync(rc, state.request, ct),
            static (GetChannelPollActionReply reply, ChannelPollActionResult state) =>
            {
                reply.Status = state.Status;
                reply.Kind = state.Kind;
                reply.ActionStatus = state.ActionStatus;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    // Private helpers, so the handlers themselves allocate nothing (NALIX037): the packet returns to its pool.
    private static int[] CopyPositions(int[] positions) => [.. positions];

    private static string[] CopyOptions(string[] options) => [.. options];
}
