// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Abstractions.Middleware;
using Nalix.Abstractions.Networking.Packets;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Handlers.Internal;
using Nx.Handlers.Protocol;
using Nx.Handlers.Session;

namespace Nx.Handlers.Middleware;

/// <summary>
/// Enforces <see cref="SharedOpCode.WireHello"/> negotiation on this specific <c>ConnectionId</c>
/// before any application opcode is dispatched. Nalix framework opcodes (<c>0x0000–0x00FF</c>) pass through untouched.
/// </summary>
[MiddlewareOrder(10)]
[MiddlewareStage(MiddlewareStage.Inbound)]
internal sealed class ProtocolGateMiddleware(ConnectionRegistry registry, ILogger logger)
    : IPacketMiddleware<IPacket>
{
    private readonly ConnectionRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));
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
        if (opCode <= WireOpCodeBands.FrameworkOpCodeMax
            || opCode == SharedOpCode.WireHello
            || _registry.HasNegotiated(context.Connection.ConnectionId))
        {
            await next(context.CancellationToken).ConfigureAwait(false);
            return;
        }

        _logger.RefusedBeforeWireHello(opCode, WireProtocol.Version);
        context.Connection.Disconnect("missing WireHello negotiation");
    }
}
