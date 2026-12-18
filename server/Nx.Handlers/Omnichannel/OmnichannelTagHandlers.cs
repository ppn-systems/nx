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
/// Handles conversation tag packets (<c>0x4030–0x403A</c>). The catalog is managed with
/// <c>omnichannel.conversation.assign</c>; applying tags needs <c>omnichannel.conversation.handle</c>. The service
/// re-checks permissions and conversation visibility for every request.
/// </summary>
[PacketHandler("Nx.OmnichannelTags")]
public sealed class OmnichannelTagHandlers
{
    private readonly IOmniTagService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelTagHandlers(IOmniTagService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4030</c>. Lists the tag catalog.</summary>
    [PacketOpcode(OmnichannelOpCode.ListOmniTags)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public async ValueTask HandleListOmniTagsAsync(IPacketContext<ListOmniTags> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<ListOmniTagsReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        OmniTagListResult result = await _service.ListAsync(rc, context.Packet.IncludeArchived, ct).ConfigureAwait(false);
        await PacketReplies.ReplyAsync<ListOmniTagsReply, OmniTagListResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Tags = state.Status == OpStatus.Ok ? OmnichannelWireMapper.ToWire(state.Tags) : [];
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4032</c>. Creates or updates a tag.</summary>
    [PacketOpcode(OmnichannelOpCode.UpsertOmniTag)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationAssign)]
    public async ValueTask HandleUpsertOmniTagAsync(IPacketContext<UpsertOmniTag> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<UpsertOmniTagReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        OmniTagUpsertOutcome outcome = await _service
            .UpsertAsync(rc, context.Packet.TagId, context.Packet.Name, context.Packet.ColorArgb, ct)
            .ConfigureAwait(false);
        await PacketReplies.ReplyAsync<UpsertOmniTagReply, OmniTagUpsertOutcome>(
            sender,
            outcome,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.TagId = state.TagId;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4034</c>. Archives or restores a tag.</summary>
    [PacketOpcode(OmnichannelOpCode.ArchiveOmniTag)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationAssign)]
    public ValueTask HandleArchiveOmniTagAsync(IPacketContext<ArchiveOmniTag> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid tagId = context.Packet.TagId;
        bool archived = context.Packet.Archived;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, tagId, archived),
            static (rc, state, ct) => state._service.SetArchivedAsync(rc, state.tagId, state.archived, ct));
    }

    /// <summary>Opcode <c>0x4036</c>. Replaces the tags of one conversation.</summary>
    [PacketOpcode(OmnichannelOpCode.SetOmniConversationTags)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleSetOmniConversationTagsAsync(IPacketContext<SetOmniConversationTags> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        Guid[] tagIds = context.Packet.TagIds ?? [];
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, conversationId, tagIds),
            static (rc, state, ct) => state._service.SetConversationTagsAsync(rc, state.conversationId, state.tagIds, ct));
    }

    /// <summary>Opcode <c>0x4038</c>. Adds and removes tags on many conversations, all-or-nothing.</summary>
    [PacketOpcode(OmnichannelOpCode.BulkTagOmniConversations)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public async ValueTask HandleBulkTagOmniConversationsAsync(IPacketContext<BulkTagOmniConversations> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<BulkTagOmniConversationsReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        BulkTagOmniConversations packet = context.Packet;
        OmniBulkTagOutcome outcome = await _service
            .BulkTagAsync(rc, packet.ConversationIds ?? [], packet.AddTagIds ?? [], packet.RemoveTagIds ?? [], ct)
            .ConfigureAwait(false);
        await PacketReplies.ReplyAsync<BulkTagOmniConversationsReply, OmniBulkTagOutcome>(
            sender,
            outcome,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Updated = state.Updated;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x403A</c>. Reorders the tag catalog.</summary>
    [PacketOpcode(OmnichannelOpCode.ReorderOmniTags)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationAssign)]
    public ValueTask HandleReorderOmniTagsAsync(IPacketContext<ReorderOmniTags> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid[] tagIds = context.Packet.TagIds ?? [];
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, tagIds),
            static (rc, state, ct) => state._service.ReorderAsync(rc, state.tagIds, ct));
    }
}
