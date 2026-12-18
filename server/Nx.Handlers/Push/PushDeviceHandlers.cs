// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Identity.S2C;
using Nx.Domain.Identity;
using Nx.Domain.Push;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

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
    public async ValueTask HandleRegisterPushDeviceAsync(IPacketContext<RegisterPushDevice> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CancellationToken ct = context.CancellationToken;
        RegisterPushDevice packet = context.Packet;
        RegisterPushDeviceOutcome outcome;

        if (_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            RegisterPushDeviceCommand command = BuildCommand(packet);
            outcome = await _service.RegisterAsync(rc, command, ct).ConfigureAwait(false);
        }
        else
        {
            outcome = new RegisterPushDeviceOutcome(OpStatus.Unauthorized, Guid.Empty);
        }

        await PacketReplies.ReplyAsync<RegisterPushDeviceReply, RegisterPushDeviceOutcome>(
            context.Sender,
            outcome,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.DeviceId = state.DeviceId;
            },
            ct).ConfigureAwait(false);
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

        Guid deviceId = context.Packet.DeviceId;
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
