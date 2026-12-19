// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles quick-reply packets (<c>0x4040–0x4048</c>). Organization scope is gated by
/// <c>omnichannel.quick_reply.manage</c> and personal scope by <c>omnichannel.conversation.handle</c> inside the
/// service (scope is part of the payload), so the packet floor is <c>omnichannel.conversation.read</c>.
/// </summary>
[PacketHandler("Nx.OmnichannelQuickReplies")]
public sealed class OmnichannelQuickReplyHandlers
{
    private readonly IQuickReplyService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelQuickReplyHandlers(IQuickReplyService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4040</c>. Lists topics and the quick replies visible to the caller.</summary>
    [PacketOpcode(OmnichannelOpCode.ListQuickReplies)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public async ValueTask HandleListQuickRepliesAsync(IPacketContext<ListQuickReplies> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<ListQuickRepliesReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        QuickReplyListResult result = await _service.ListAsync(rc, ct).ConfigureAwait(false);
        await PacketReplies.ReplyAsync<ListQuickRepliesReply, QuickReplyListResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                if (state.Status == OpStatus.Ok)
                {
                    reply.Topics = OmnichannelWireMapper.ToWire(state.Topics);
                    reply.QuickReplies = OmnichannelWireMapper.ToWire(state.QuickReplies);
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4042</c>. Creates or updates a quick reply template.</summary>
    [PacketOpcode(OmnichannelOpCode.UpsertQuickReplyTemplate)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public async ValueTask HandleUpsertQuickReplyTemplateAsync(IPacketContext<UpsertQuickReplyTemplate> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<UpsertQuickReplyTemplateReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        UpsertQuickReplyTemplateCommand command = OmnichannelWireMapper.ToCommand(context.Packet.QuickReply);
        QuickReplyUpsertOutcome outcome = await _service.UpsertAsync(rc, command, ct).ConfigureAwait(false);
        await PacketReplies.ReplyAsync<UpsertQuickReplyTemplateReply, QuickReplyUpsertOutcome>(
            sender,
            outcome,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.QuickReplyId = state.QuickReplyId;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4044</c>. Deletes a quick reply template.</summary>
    [PacketOpcode(OmnichannelOpCode.DeleteQuickReplyTemplate)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleDeleteQuickReplyTemplateAsync(IPacketContext<DeleteQuickReplyTemplate> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid quickReplyId = context.Packet.QuickReplyId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, quickReplyId),
            static (rc, state, ct) => state._service.DeleteAsync(rc, state.quickReplyId, ct));
    }

    /// <summary>Opcode <c>0x4046</c>. Creates or updates a quick-reply topic.</summary>
    [PacketOpcode(OmnichannelOpCode.UpsertQuickReplyTopic)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelQuickReplyManage)]
    public async ValueTask HandleUpsertQuickReplyTopicAsync(IPacketContext<UpsertQuickReplyTopic> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<UpsertQuickReplyTopicReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        QuickReplyTopicWire topic = context.Packet.Topic;
        QuickReplyTopicUpsertOutcome outcome = await _service
            .UpsertTopicAsync(rc, topic.TopicId, topic.Name, topic.ColorArgb, topic.SortOrder, ct)
            .ConfigureAwait(false);
        await PacketReplies.ReplyAsync<UpsertQuickReplyTopicReply, QuickReplyTopicUpsertOutcome>(
            sender,
            outcome,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.TopicId = state.TopicId;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4048</c>. Deletes a quick-reply topic; its quick replies keep working without a topic.</summary>
    [PacketOpcode(OmnichannelOpCode.DeleteQuickReplyTopic)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelQuickReplyManage)]
    public ValueTask HandleDeleteQuickReplyTopicAsync(IPacketContext<DeleteQuickReplyTopic> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid topicId = context.Packet.TopicId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, topicId),
            static (rc, state, ct) => state._service.DeleteTopicAsync(rc, state.topicId, ct));
    }
}
