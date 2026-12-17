// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Abstractions.Middleware;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Contracts.Common;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Middleware;

/// <summary>
/// Enforces authenticated principal presence and fine-grained <see cref="NxRequireAttribute"/> authorization
/// before application handlers execute.
/// </summary>
[MiddlewareOrder(100)]
[MiddlewareStage(MiddlewareStage.Inbound)]
internal sealed partial class OrganizationScopeMiddleware(NxConnectionRegistry registry, ILogger logger)
    : IPacketMiddleware<IPacket>
{
    private const ushort NalixFrameworkOpCodeMax = 0x00FF;

    private readonly NxConnectionRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public async ValueTask InvokeAsync(IPacketContext<IPacket> context, Func<CancellationToken, ValueTask> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (context.Connection.IsDisposed)
        {
            return;
        }

        ushort opCode = context.Packet.Header.OpCode;
        if (opCode <= NalixFrameworkOpCodeMax || opCode == SharedOpCode.WireHello)
        {
            await next(context.CancellationToken).ConfigureAwait(false);
            return;
        }

        PermissionLevel requiredLevel = context.Attributes.Permission?.Level ?? PermissionLevel.NONE;
        NxRequireAttribute? nxRequire = context.Attributes.GetCustomAttribute<NxRequireAttribute>();

        if (requiredLevel < PermissionLevel.GUEST && nxRequire is null)
        {
            await next(context.CancellationToken).ConfigureAwait(false);
            return;
        }

        if (!_registry.TryGetPrincipal(context.Connection.ConnectionId, out NxAuthenticatedPrincipal? principal)
            || principal is null)
        {
            LogMissingPrincipal(_logger, context.Connection.ConnectionId, opCode);
            await PacketReplies.SendMutationAsync(
                context.Sender,
                OpStatus.Unauthorized,
                opCode,
                context.CancellationToken).ConfigureAwait(false);
            return;
        }

        if (nxRequire is not null
            && !RolePermissions.HasPermission(principal.Role, principal.Capabilities, nxRequire.Permission))
        {
            LogPermissionDenied(_logger, principal.OrganizationId.Value, principal.MemberId.Value, opCode);
            await PacketReplies.SendMutationAsync(
                context.Sender,
                OpStatus.Forbidden,
                opCode,
                context.CancellationToken).ConfigureAwait(false);
            return;
        }

        await next(context.CancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(
        EventId = 1002,
        Level = LogLevel.Warning,
        Message = "Rejected unauthenticated opcode 0x{OpCode:X4} on connection {ConnectionId}.")]
    private static partial void LogMissingPrincipal(ILogger logger, ulong connectionId, ushort opCode);

    [LoggerMessage(
        EventId = 1003,
        Level = LogLevel.Warning,
        Message = "Permission denied for organization {OrganizationId}, member {MemberId} on opcode 0x{OpCode:X4}.")]
    private static partial void LogPermissionDenied(ILogger logger, Guid organizationId, Guid memberId, ushort opCode);
}
