// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Abstractions.Middleware;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.Codec.Pooling;
using Nalix.Codec.ProtocolFrames;
using Nalix.Runtime.Extensions;
using Nx.Handlers.Throttling;

namespace Nx.Handlers.Middleware;

/// <summary>
/// Replaces Nalix <c>RateLimitMiddleware</c>: limits each connection at the handler's own <c>[PacketRateLimit]</c> values and
/// bounds the whole client address at a configured multiple of them, so an office behind one NAT address is not one bucket.
/// </summary>
[MiddlewareOrder(50)]
[MiddlewareStage(MiddlewareStage.Inbound)]
internal sealed class ScopedRateLimitMiddleware(ScopedRateLimiter limiter, ILogger logger)
    : IPacketMiddleware<IPacket>
{
    private readonly ScopedRateLimiter _limiter = limiter ?? throw new ArgumentNullException(nameof(limiter));
    private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public async ValueTask InvokeAsync(IPacketContext<IPacket> context, Func<CancellationToken, ValueTask> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        IConnection connection = context.Connection;
        if (connection.IsDisposed)
        {
            return;
        }

        INetworkEndpoint? endpoint = connection.NetworkEndpoint;
        if (endpoint is null)
        {
            return; // Fail closed: no resolvable address means no admission, and nobody to answer.
        }

        ulong connectionId = connection.ConnectionId;
        ushort opCode = context.Packet.Header.OpCode;
        PacketRateLimitAttribute? rl = context.Attributes.RateLimit;
        RateLimitVerdict verdict = rl is null || rl.RequestsPerSecond <= 0 || rl.Burst <= 0
            ? this._limiter.EvaluateUnattributed(connectionId, endpoint)
            : this._limiter.EvaluateAttributed(connectionId, endpoint, opCode, rl.RequestsPerSecond, rl.Burst);

        if (verdict.Allowed)
        {
            await next(context.CancellationToken).ConfigureAwait(false);
            return;
        }

        this._logger.RateLimited(opCode, verdict.DeniedBy, verdict.RetryAfterMs);
        if (this._limiter.TryAcquireDirective(connectionId))
        {
            await SendRateLimitedAsync(context, opCode, verdict.RetryAfterMs).ConfigureAwait(false);
        }
    }

    private static async ValueTask SendRateLimitedAsync(IPacketContext<IPacket> context, ushort opCode, int retryAfterMs)
    {
        try
        {
            using PacketScope<Directive> lease = PacketFactory<Directive>.Acquire();
            lease.Value.Initialize(
                ControlType.FAIL,
                ProtocolReason.RATE_LIMITED,
                ProtocolAdvice.RETRY,
                context.Packet.Header.SequenceId,
                PacketFlags.NONE,
                ControlFlags.IS_TRANSIENT,
                opCode,
                (uint)Math.Max(0, retryAfterMs),
                0);
            await context.Connection.SendAsync(lease.Value, true, context.CancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Best effort: the denied packet is already dropped and the client will retry or time out.
        }
    }
}
