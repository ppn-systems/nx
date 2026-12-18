// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Identity.S2C;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles organization audit log queries (<c>0x1030</c>).
/// </summary>
[PacketHandler("Nx.Identity.Audit")]
public sealed class AuditLogHandlers
{
    private readonly IAuditLogService _auditLogService;
    private readonly ConnectionRegistry _registry;

    internal AuditLogHandlers(IAuditLogService auditLogService, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(auditLogService);
        ArgumentNullException.ThrowIfNull(registry);

        _auditLogService = auditLogService;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x1030</c>. Lists one filtered, keyset-paged page of the organization audit log.</summary>
    [PacketOpcode(IdentityOpCode.ListAuditLog)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    // No [RequirePermission]: OrganizationScopeMiddleware would answer with MutationResult; AuditLogService enforces
    // compliance.audit.read and replies with ListAuditLogReply(Status = Forbidden).
    public async ValueTask HandleListAuditLogAsync(IPacketContext<ListAuditLog> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        ListAuditLog packet = context.Packet;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendReplyAsync(sender, OpStatus.Unauthorized, [], false, ct).ConfigureAwait(false);
            return;
        }

        if (!IdentityWireMapper.TryToAuditLogQuery(packet, out AuditLogQuery query))
        {
            await SendReplyAsync(sender, OpStatus.Invalid, [], false, ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, IReadOnlyList<AuditLogListItem> items, bool hasMore) = await _auditLogService
            .ListAsync(rc, query, ct)
            .ConfigureAwait(false);

        await SendReplyAsync(sender, status, IdentityWireMapper.ToWireAuditEntries(items), hasMore, ct).ConfigureAwait(false);
    }

    private static ValueTask SendReplyAsync(
        IPacketSender sender,
        OpStatus status,
        AuditEntryWire[] entries,
        bool hasMore,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<ListAuditLogReply, (OpStatus Status, AuditEntryWire[] Entries, bool HasMore)>(
            sender,
            (status, entries, hasMore),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Entries = state.Entries;
                reply.HasMore = state.HasMore;
            },
            ct);
}
