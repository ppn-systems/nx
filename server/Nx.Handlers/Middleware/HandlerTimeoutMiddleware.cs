// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Abstractions.Middleware;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Networking.Protocols;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Middleware;

/// <summary>
/// Answers an expired <c>[PacketTimeout]</c> with a <c>TIMEOUT</c> rejection. It sits just inside Nalix
/// <c>TimeoutMiddleware</c> (order 75), which would otherwise answer with a directive that no client call ends on and that
/// is sent at most once per cooldown on a connection.
/// </summary>
[MiddlewareOrder(80)]
[MiddlewareStage(MiddlewareStage.Inbound)]
internal sealed class HandlerTimeoutMiddleware(ILogger logger) : IPacketMiddleware<IPacket>
{
    private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public async ValueTask InvokeAsync(IPacketContext<IPacket> context, Func<CancellationToken, ValueTask> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        try
        {
            await next(context.CancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
            when (!context.CancellationToken.IsCancellationRequested && !context.Connection.IsDisposed)
        {
            // Nalix passes on only a cancellation of the running token; with the connection alive that is the time limit.
            _logger.HandlerTimedOut(
                context.Connection.ConnectionId,
                context.Packet.Header.OpCode,
                MiddlewareFaults.Describe(ex));
            await MiddlewareFaults.RejectAsync(context, ProtocolReason.TIMEOUT, ProtocolAdvice.RETRY, ControlFlags.IS_TRANSIENT)
                .ConfigureAwait(false);
        }
    }
}
