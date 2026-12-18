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
/// <see cref="IOmniQuickReplyRules"/> backed by the shared <see cref="OmniQuickReplyTemplate"/> contract, so the
/// server and the client composer validate shortcuts, variables and limits identically.
/// </summary>
public sealed class OmniQuickReplyContractRules : IOmniQuickReplyRules
{
    /// <inheritdoc />
    public int BodyMaxLength => OmniQuickReplyTemplate.BodyMaxLength;

    /// <inheritdoc />
    public int MaxAttachments => OmniQuickReplyTemplate.MaxAttachments;

    /// <inheritdoc />
    public int TagNameMinLength => OmniQuickReplyTemplate.TagNameMinLength;

    /// <inheritdoc />
    public int TagNameMaxLength => OmniQuickReplyTemplate.TagNameMaxLength;

    /// <inheritdoc />
    public bool IsValidShortcut(string? shortcut) => OmniQuickReplyTemplate.IsValidShortcut(shortcut);

    /// <inheritdoc />
    public string FoldShortcut(string? shortcut) => OmniQuickReplyTemplate.FoldShortcut(shortcut);

    /// <inheritdoc />
    public bool IsValidBody(string body) => OmniQuickReplyTemplate.TryValidate(body, out _);
}

/// <summary>
/// Handles quick-reply packets (<c>0x4040–0x4048</c>). Organization scope is gated by
/// <c>omnichannel.quick_reply.manage</c> and personal scope by <c>omnichannel.conversation.handle</c> inside the
/// service (scope is part of the payload), so the packet floor is <c>omnichannel.conversation.read</c>.
/// </summary>
[PacketHandler("Nx.OmnichannelQuickReplies")]
public sealed class OmnichannelQuickReplyHandlers
{
    private readonly IOmniQuickReplyService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelQuickReplyHandlers(IOmniQuickReplyService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4040</c>. Lists topics and the quick replies visible to the caller.</summary>
    [PacketOpcode(OmnichannelOpCode.ListOmniQuickReplies)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public async ValueTask HandleListOmniQuickRepliesAsync(IPacketContext<ListOmniQuickReplies> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<ListOmniQuickRepliesReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        OmniQuickReplyListResult result = await _service.ListAsync(rc, ct).ConfigureAwait(false);
        await PacketReplies.ReplyAsync<ListOmniQuickRepliesReply, OmniQuickReplyListResult>(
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

    /// <summary>Opcode <c>0x4042</c>. Creates or updates a quick reply.</summary>
    [PacketOpcode(OmnichannelOpCode.UpsertOmniQuickReply)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public async ValueTask HandleUpsertOmniQuickReplyAsync(IPacketContext<UpsertOmniQuickReply> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<UpsertOmniQuickReplyReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        UpsertOmniQuickReplyCommand command = OmnichannelWireMapper.ToCommand(context.Packet.QuickReply);
        OmniQuickReplyUpsertOutcome outcome = await _service.UpsertAsync(rc, command, ct).ConfigureAwait(false);
        await PacketReplies.ReplyAsync<UpsertOmniQuickReplyReply, OmniQuickReplyUpsertOutcome>(
            sender,
            outcome,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.QuickReplyId = state.QuickReplyId;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4044</c>. Deletes a quick reply.</summary>
    [PacketOpcode(OmnichannelOpCode.DeleteOmniQuickReply)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleDeleteOmniQuickReplyAsync(IPacketContext<DeleteOmniQuickReply> context)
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
    [PacketOpcode(OmnichannelOpCode.UpsertOmniQuickReplyTopic)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelQuickReplyManage)]
    public async ValueTask HandleUpsertOmniQuickReplyTopicAsync(IPacketContext<UpsertOmniQuickReplyTopic> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<UpsertOmniQuickReplyTopicReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        OmniQuickReplyTopicWire topic = context.Packet.Topic;
        OmniQuickReplyTopicUpsertOutcome outcome = await _service
            .UpsertTopicAsync(rc, topic.TopicId, topic.Name, topic.ColorArgb, topic.SortOrder, ct)
            .ConfigureAwait(false);
        await PacketReplies.ReplyAsync<UpsertOmniQuickReplyTopicReply, OmniQuickReplyTopicUpsertOutcome>(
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
    [PacketOpcode(OmnichannelOpCode.DeleteOmniQuickReplyTopic)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelQuickReplyManage)]
    public ValueTask HandleDeleteOmniQuickReplyTopicAsync(IPacketContext<DeleteOmniQuickReplyTopic> context)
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
