// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Audit.C2S;
using Nx.Contracts.Identity.Audit.S2C;
using Nx.Domain.Common;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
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
    [PermissionCheckedByService(Permissions.ComplianceAuditRead)]
    public ValueTask HandleListAuditLogAsync(IPacketContext<ListAuditLog> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        ListAuditLog packet = context.Packet;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListAuditLog, ListAuditLogReply, (IAuditLogService Service, ListAuditLog Packet), (OpStatus Status, AuditEntryWire[] Entries, bool HasMore, PageTotal Total)>(
            context,
            this._registry,
            (this._auditLogService, packet),
            static async (rc, state, ct) =>
            {
                if (!IdentityWireMapper.TryToAuditLogQuery(state.Packet, out AuditLogQuery query))
                {
                    return (OpStatus.Invalid, [], false, default);
                }

                (OpStatus status, IReadOnlyList<AuditLogListItem> items, bool hasMore, PageTotal total) = await state.Service
                    .ListAsync(rc, query, ct)
                    .ConfigureAwait(false);
                return (status, IdentityWireMapper.ToWireAuditEntries(items), hasMore, total);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Entries = res.Entries;
                reply.HasMore = res.HasMore;
                reply.Total = res.Total.Total;
                reply.TotalIsMore = res.Total.IsMore;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Entries = [];
                reply.HasMore = false;
                reply.Total = 0;
                reply.TotalIsMore = false;
            });
    }

}
