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
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Storage;

/// <summary>Handles the storage use and limit of the caller's organization.</summary>
[PacketHandler("Nx.Storage.Usage")]
public sealed class StorageUsageHandlers
{
    private static readonly StorageUsageOutcome s_unauthorized = new(OpStatus.Unauthorized, null, 0, 0);

    private readonly IStorageUsageService _service;
    private readonly ConnectionRegistry _registry;

    internal StorageUsageHandlers(IStorageUsageService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x6006</c>. Reads the use, limit and ceiling. It sums every stored file, hence the low rate.</summary>
    [PacketOpcode(StorageOpCode.RequestStorageUsage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(1, 10)]
    [PacketTimeout(15_000)]
    // No [RequirePermission]: the middleware would answer with MutationResult; the service enforces
    // organization.settings.manage and the reply carries Status = Forbidden.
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
