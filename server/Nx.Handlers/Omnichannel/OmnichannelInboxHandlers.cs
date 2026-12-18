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
/// Handles the filtered inbox, contact profile and bulk mark-read packets (<c>0x4050–0x4056</c>). Handlers with a typed
/// reply carry no <c>[RequirePermission]</c>: a denied attribute would be answered with the common mutation result, so the
/// service enforces <c>omnichannel.conversation.read</c> and replies with the typed packet carrying <c>Forbidden</c>.
/// Search text and phone numbers are never logged.
/// </summary>
[PacketHandler("Nx.OmnichannelInbox")]
public sealed class OmnichannelInboxHandlers
{
    private readonly IOmniInboxService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelInboxHandlers(IOmniInboxService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4050</c>. Filtered, searchable, keyset-paged inbox query.</summary>
    [PacketOpcode(OmnichannelOpCode.QueryConversations)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(10_000)]
    public async ValueTask HandleQueryConversationsAsync(IPacketContext<QueryConversations> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<QueryConversationsReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        QueryConversations packet = context.Packet;
        OmniInboxQueryResult result = await _service
            .QueryAsync(rc, OmnichannelWireMapper.ToDomain(packet.Query), packet.CursorSortKeyUnixMs, packet.CursorConversationId, packet.Limit, ct)
            .ConfigureAwait(false);
        await PacketReplies.ReplyAsync<QueryConversationsReply, OmniInboxQueryResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Conversations = state.Status == OpStatus.Ok ? OmnichannelWireMapper.ToWire(state.Rows) : [];
                reply.NextCursorSortKeyUnixMs = state.NextCursorSortKeyUnixMs;
                reply.NextCursorConversationId = state.NextCursorConversationId;
                reply.HasMore = state.HasMore;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4052</c>. Reads a contact profile (follows merges).</summary>
    [PacketOpcode(OmnichannelOpCode.GetContact)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    public async ValueTask HandleGetContactAsync(IPacketContext<GetContact> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<GetContactReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        OmniContactResult result = await _service.GetContactAsync(rc, context.Packet.ContactId, ct).ConfigureAwait(false);
        await PacketReplies.ReplyAsync<GetContactReply, OmniContactResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                if (state.Contact is not null)
                {
                    reply.Contact = OmnichannelWireMapper.ToWire(state.Contact);
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4054</c>. Sets the agent-edited name and phone of a contact.</summary>
    [PacketOpcode(OmnichannelOpCode.UpdateContact)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleUpdateContactAsync(IPacketContext<UpdateContact> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid contactId = context.Packet.ContactId;
        string displayName = context.Packet.DisplayName ?? string.Empty;
        string phone = context.Packet.Phone ?? string.Empty;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, contactId, displayName, phone),
            static (rc, state, ct) => state._service.UpdateContactAsync(rc, state.contactId, state.displayName, state.phone, ct));
    }

    /// <summary>Opcode <c>0x4056</c>. Marks many conversations read; invisible ids are skipped.</summary>
    [PacketOpcode(OmnichannelOpCode.BulkMarkConversationsRead)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(10_000)]
    public async ValueTask HandleBulkMarkConversationsReadAsync(IPacketContext<BulkMarkConversationsRead> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<BulkMarkConversationsReadReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        OmniBulkReadOutcome outcome = await _service
            .BulkMarkReadAsync(rc, context.Packet.ConversationIds ?? [], ct)
            .ConfigureAwait(false);
        await PacketReplies.ReplyAsync<BulkMarkConversationsReadReply, OmniBulkReadOutcome>(
            sender,
            outcome,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Updated = state.Updated;
            },
            ct).ConfigureAwait(false);
    }
}
