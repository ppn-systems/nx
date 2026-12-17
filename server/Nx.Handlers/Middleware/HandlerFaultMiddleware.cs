// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Abstractions.Middleware;
using Nalix.Abstractions.Networking.Packets;
using Nx.Contracts.Common;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Middleware;

/// <summary>
/// Catches unexpected handler exceptions, logs correlation metadata without PII, and replies with
/// <see cref="OpStatus.Fault"/> so requests never hang.
/// </summary>
[MiddlewareOrder(110)]
[MiddlewareStage(MiddlewareStage.Inbound)]
internal sealed partial class HandlerFaultMiddleware(ILogger logger) : IPacketMiddleware<IPacket>
{
    private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Terminal fault boundary converts unhandled handler exceptions into OpStatus.Fault replies.")]
    public async ValueTask InvokeAsync(IPacketContext<IPacket> context, Func<CancellationToken, ValueTask> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        try
        {
            await next(context.CancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Guid correlationId = Guid.CreateVersion7();
            ushort opCode = context.Packet.Header.OpCode;
            LogUnhandledFault(_logger, ex, correlationId, context.Connection.ConnectionId, opCode);

            if (!context.Connection.IsDisposed)
            {
                await PacketReplies.SendMutationAsync(
                    context.Sender,
                    OpStatus.Fault,
                    opCode,
                    CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(
        EventId = 1004,
        Level = LogLevel.Error,
        Message = "Unhandled handler exception CorrelationId={CorrelationId}, ConnectionId={ConnectionId}, OpCode=0x{OpCode:X4}.")]
    private static partial void LogUnhandledFault(
        ILogger logger,
        Exception exception,
        Guid correlationId,
        ulong connectionId,
        ushort opCode);
}
