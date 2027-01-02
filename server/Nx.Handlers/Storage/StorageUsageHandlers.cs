// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Storage;

/// <summary>Handles the storage use and limit of the caller's organization.</summary>
[PacketHandler("Nx.Storage.Usage")]
public sealed class StorageUsageHandlers
{
    private static readonly StorageUsageOutcome s_unauthorized = new(OpStatus.Unauthorized, null, 0, 0);

    private static readonly StorageLevelOutcome s_unauthorizedLevel = new(OpStatus.Unauthorized, 0, 0);

    private readonly IStorageUsageService _service;
    private readonly ConnectionRegistry _registry;

    internal StorageUsageHandlers(IStorageUsageService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x6006</c>. Reads the figures, limit and ceiling.</summary>
    // Only the storage page sends it, on opening, after a save and on retry. The rate only stops a loop: the cost on the
    // database is bounded by the service, one query per organization a minute, however many ask. The timeout covers the
    // wait for that query (about 5 s at a million files).
    [PacketOpcode(StorageOpCode.RequestStorageUsage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(1, 10)]
    [PacketTimeout(15_000)]
    // No [RequirePermission]: the middleware would answer with MutationResult; the service enforces
    // organization.settings.manage and the reply carries Status = Forbidden.
    [PermissionCheckedByService(Permissions.OrganizationSettingsManage)]
    public ValueTask HandleRequestStorageUsageAsync(IPacketContext<RequestStorageUsage> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<RequestStorageUsage, RequestStorageUsageReply, IStorageUsageService, StorageUsageOutcome>(
            context,
            _registry,
            _service,
            static (rc, service, ct) => service.GetUsageAsync(rc, ct),
            static (reply, result) => StorageWireMapper.Fill(reply, result),
            static (reply, _) => StorageWireMapper.Fill(reply, s_unauthorized));
    }

    /// <summary>Opcode <c>0x6009</c>. Reads the use against the limit for the overview.</summary>
    [PacketOpcode(StorageOpCode.RequestStorageLevel)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    // No [RequirePermission], as above.
    [PermissionCheckedByService(Permissions.OrganizationSettingsManage)]
    public ValueTask HandleRequestStorageLevelAsync(IPacketContext<RequestStorageLevel> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<RequestStorageLevel, RequestStorageLevelReply, IStorageUsageService, StorageLevelOutcome>(
            context,
            _registry,
            _service,
            static (rc, service, ct) => service.GetLevelAsync(rc, ct),
            static (reply, result) => StorageWireMapper.Fill(reply, result),
            static (reply, _) => StorageWireMapper.Fill(reply, s_unauthorizedLevel));
    }

    /// <summary>Opcode <c>0x6008</c>. Sets or removes the organization's storage limit.</summary>
    [PacketOpcode(StorageOpCode.SetStorageLimit)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationSettingsManage)]
    public ValueTask HandleSetStorageLimitAsync(IPacketContext<SetStorageLimit> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        long limitBytes = context.Packet.LimitBytes;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, limitBytes),
            static (rc, state, ct) => state._service.SetLimitAsync(rc, state.limitBytes, ct));
    }
}
