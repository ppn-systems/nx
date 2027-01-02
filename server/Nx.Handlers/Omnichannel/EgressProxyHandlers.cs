// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Proxies.C2S;
using Nx.Contracts.Omnichannel.Proxies.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles egress proxy packets (<c>0x4090–0x4098</c>). Every request needs channel account management, here and again in
/// the service.
/// </summary>
[PacketHandler("Nx.OmnichannelProxies")]
public sealed class EgressProxyHandlers
{
    private readonly IEgressProxyService _service;
    private readonly ConnectionRegistry _registry;

    internal EgressProxyHandlers(IEgressProxyService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4090</c>. Lists the organization's egress proxies.</summary>
    [PacketOpcode(OmnichannelOpCode.ListEgressProxies)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleListEgressProxiesAsync(IPacketContext<ListEgressProxies> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            _service,
            static (rc, state, ct) => state.ListAsync(rc, ct),
            static (ListEgressProxiesReply reply, ListEgressProxiesResult state) =>
            {
                reply.Status = state.Status;
                reply.Proxies = state.Status == OpStatus.Ok ? ChannelAccountWireMapper.ToWire(state.Proxies) : [];
                reply.CanStoreCredentials = state.CanStoreCredentials;
                reply.ServerCountry = state.Status == OpStatus.Ok ? state.ServerCountry : string.Empty;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4092</c>. Creates or changes an egress proxy.</summary>
    [PacketOpcode(OmnichannelOpCode.UpsertEgressProxy)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleUpsertEgressProxyAsync(IPacketContext<UpsertEgressProxy> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        UpsertEgressProxy packet = context.Packet;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, packet),
            static (rc, state, ct) => state._service.UpsertAsync(rc, ToCommand(state.packet), ct),
            static (UpsertEgressProxyReply reply, OpStatus status) => reply.Status = status,
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4094</c>. Deletes an egress proxy no account uses.</summary>
    [PacketOpcode(OmnichannelOpCode.DeleteEgressProxy)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleDeleteEgressProxyAsync(IPacketContext<DeleteEgressProxy> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid proxyId = context.Packet.ProxyId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, proxyId),
            static (rc, state, ct) => state._service.DeleteAsync(rc, state.proxyId, ct));
    }

    /// <summary>Opcode <c>0x4096</c>. Assigns or removes the egress proxy of a channel account.</summary>
    [PacketOpcode(OmnichannelOpCode.SetChannelAccountProxy)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleSetChannelAccountProxyAsync(IPacketContext<SetChannelAccountProxy> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid accountId = context.Packet.ChannelAccountId;
        Guid proxyId = context.Packet.ProxyId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, accountId, proxyId),
            static (rc, state, ct) => state._service.AssignAsync(rc, state.accountId, state.proxyId, ct));
    }

    /// <summary>Opcode <c>0x4098</c>. Queues a check of an egress proxy; each check connects to the provider, so the limit is low.</summary>
    [PacketOpcode(OmnichannelOpCode.CheckEgressProxy)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(3, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleCheckEgressProxyAsync(IPacketContext<CheckEgressProxy> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid proxyId = context.Packet.ProxyId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, proxyId),
            static (rc, state, ct) => state._service.CheckAsync(rc, state.proxyId, ct));
    }

    // Read on the dispatch thread, before the first await: the packet is pooled.
    private static UpsertEgressProxyCommand ToCommand(UpsertEgressProxy packet) => new(
        packet.ProxyId,
        packet.Name,
        packet.Kind,
        packet.Host,
        packet.Port,
        packet.UserName,
        packet.Password,
        packet.RemoveCredentials);
}
