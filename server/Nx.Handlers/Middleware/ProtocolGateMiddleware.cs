// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Abstractions.Middleware;
using Nalix.Abstractions.Networking.Packets;
using Nx.Contracts.Common;
using Nx.Handlers.Session;

namespace Nx.Handlers.Middleware;

/// <summary>
/// Enforces <see cref="SharedOpCode.WireHello"/> negotiation on this specific <c>ConnectionId</c>
/// before any application opcode is dispatched. Nalix framework opcodes (<c>0x0000–0x00FF</c>) pass through untouched.
/// </summary>
[MiddlewareOrder(10)]
[MiddlewareStage(MiddlewareStage.Inbound)]
internal sealed partial class ProtocolGateMiddleware(NxConnectionRegistry registry, ILogger logger)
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
        if (opCode <= NalixFrameworkOpCodeMax
            || opCode == SharedOpCode.WireHello
            || _registry.HasNegotiated(context.Connection.ConnectionId))
        {
            await next(context.CancellationToken).ConfigureAwait(false);
            return;
        }

        LogRefused(_logger, opCode, WireProtocol.Version);
        context.Connection.Disconnect("missing WireHello negotiation");
    }

    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Warning,
        Message = "Refused opcode 0x{OpCode:X4} before WireHello negotiation (required version {RequiredVersion}).")]
    private static partial void LogRefused(ILogger logger, ushort opCode, ushort requiredVersion);
}
