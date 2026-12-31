// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Push;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Push.C2S;
using Nx.Contracts.Identity.Push.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Push;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Push;

/// <summary>
/// Handles client push device registration and unregistration for the authenticated caller.
/// </summary>
[PacketHandler("Nx.PushDevice")]
public sealed class PushDeviceHandlers
{
    private readonly IPushDeviceService _service;
    private readonly ConnectionRegistry _registry;

    internal PushDeviceHandlers(IPushDeviceService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x1020</c>. Registers the caller's push token for the current device session.</summary>
    [PacketOpcode(IdentityOpCode.RegisterPushDevice)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleRegisterPushDeviceAsync(IPacketContext<RegisterPushDevice> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RegisterPushDeviceCommand command = BuildCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<RegisterPushDevice, RegisterPushDeviceReply, (IPushDeviceService Service, RegisterPushDeviceCommand Command), RegisterPushDeviceOutcome>(
            context,
            this._registry,
            (this._service, command),
            static (rc, state, ct) => state.Service.RegisterAsync(rc, state.Command, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.PushDeviceId = res.DeviceId;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.PushDeviceId = Guid.Empty;
            });
    }

    /// <summary>Opcode <c>0x1022</c>. Unregisters one of the caller's push devices.</summary>
    [PacketOpcode(IdentityOpCode.UnregisterPushDevice)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleUnregisterPushDeviceAsync(IPacketContext<UnregisterPushDevice> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid deviceId = context.Packet.PushDeviceId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, deviceId),
            static (rc, state, ct) => state._service.UnregisterAsync(rc, state.deviceId, ct));
    }

    private static RegisterPushDeviceCommand BuildCommand(RegisterPushDevice packet)
        => new()
        {
            Provider = (PushProvider)(short)packet.Provider,
            Platform = (PushPlatform)(short)packet.Platform,
            Token = packet.Token,
            AppId = packet.AppId,
            Locale = packet.Locale,
        };
}
