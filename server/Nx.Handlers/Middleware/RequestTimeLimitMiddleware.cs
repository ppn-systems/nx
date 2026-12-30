// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Abstractions.Middleware;
using Nalix.Abstractions.Networking.Packets;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Middleware;

/// <summary>
/// Logs a warning when a request is still running at its <c>[PacketTimeout]</c> limit, and sends nothing. An expired limit
/// does not stop a handler: it may still commit, so a rejection here could report a failure for something that happens.
/// The one reply stays the handler's own, or the Nalix rejection when it throws. A handler that never ends leaves the client
/// to its own timeout, which is an honest "unknown".
/// </summary>
/// <remarks>
/// It takes the place of Nalix <c>TimeoutMiddleware</c>, which must not be registered beside it: that one stops waiting at
/// the limit, sends a <c>TIMEOUT</c> directive and drops what the handler throws afterwards.
/// </remarks>
[MiddlewareOrder(75)]
[MiddlewareStage(MiddlewareStage.Inbound)]
internal sealed class RequestTimeLimitMiddleware(ILogger logger) : IPacketMiddleware<IPacket>
{
    private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public async ValueTask InvokeAsync(IPacketContext<IPacket> context, Func<CancellationToken, ValueTask> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        int limitMs = context.Attributes.Timeout?.TimeoutMilliseconds ?? 0;
        if (limitMs <= 0)
        {
            await next(context.CancellationToken).ConfigureAwait(false);
            return;
        }

        using CancellationTokenSource limit = new(limitMs);
        using CancellationTokenRegistration warning =
            this.WarnWhenCancelled(limit.Token, context.Connection.ConnectionId, context.Packet.Header.OpCode, limitMs);

        await next(context.CancellationToken).ConfigureAwait(false);
    }

    // The values are copied: the context is pooled.
    private CancellationTokenRegistration WarnWhenCancelled(CancellationToken limit, ulong connectionId, ushort opCode, int limitMs)
        => limit.UnsafeRegister(
            static state =>
            {
                (ILogger logger, ulong id, ushort code, int ms) = ((ILogger, ulong, ushort, int))state!;
                logger.RequestOverTimeLimit(id, code, ms);
            },
            (_logger, connectionId, opCode, limitMs));
}
