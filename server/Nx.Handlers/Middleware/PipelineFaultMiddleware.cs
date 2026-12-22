// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Abstractions.Middleware;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.Runtime.Extensions;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Middleware;

/// <summary>
/// The fault boundary around every other Nx middleware: an exception that leaves one of them is logged once and the request
/// is rejected, so the client never waits for its own timeout. Nothing after the faulting step runs. What a handler throws
/// does not arrive here: Nalix catches, logs and rejects it in its terminal step.
/// </summary>
[MiddlewareOrder(0)]
[MiddlewareStage(MiddlewareStage.Inbound)]
internal sealed class PipelineFaultMiddleware(ILogger logger) : IPacketMiddleware<IPacket>
{
    private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The pipeline fault boundary turns any unhandled exception into one rejection.")]
    public async ValueTask InvokeAsync(IPacketContext<IPacket> context, Func<CancellationToken, ValueTask> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        try
        {
            await next(context.CancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested || context.Connection.IsDisposed)
        {
            // The connection or the dispatcher is going away: there is nobody to answer and nothing went wrong.
        }
        catch (ObjectDisposedException) when (context.Connection.IsDisposed)
        {
            // The same, seen as a use of the closed connection.
        }
        catch (Exception ex)
        {
            _logger.PipelineFault(
                Guid.CreateVersion7(),
                context.Connection.ConnectionId,
                context.Packet.Header.OpCode,
                Describe(ex));

            if (!context.Connection.IsDisposed)
            {
                // A FAIL directive with the request's sequence id ends a waiting client call of every shape; a typed
                // request ignores a MutationResult.
                await context.Sender.SendAsync(
                    ControlType.FAIL,
                    ProtocolReason.INTERNAL_ERROR,
                    ProtocolAdvice.NONE,
                    new ControlDirectiveOptions(ControlFlags.NONE, context.Packet.Header.SequenceId, context.Packet.Header.OpCode))
                    .ConfigureAwait(false);
            }
        }
    }

    // Exception types and stack traces, outermost first. Messages are left out: they are free text and may quote personal data.
    private static string Describe(Exception exception)
    {
        StringBuilder description = new();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            _ = description.AppendLine(current.GetType().FullName).AppendLine(current.StackTrace);
        }

        return description.ToString();
    }
}
