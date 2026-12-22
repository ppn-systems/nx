// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.Runtime.Extensions;

namespace Nx.Handlers.Middleware;

/// <summary>What the fault boundaries of the dispatch pipeline share.</summary>
internal static class MiddlewareFaults
{
    /// <summary>
    /// Rejects the request with a <c>FAIL</c> directive carrying its sequence id. It is the only reply that ends a waiting
    /// client call of every shape: a typed request ignores a <c>MutationResult</c>, and no client call ends on a directive
    /// of another type.
    /// </summary>
    internal static Task RejectAsync(
        IPacketContext<IPacket> context,
        ProtocolReason reason,
        ProtocolAdvice advice,
        ControlFlags flags)
        => context.Sender.SendAsync(
            ControlType.FAIL,
            reason,
            advice,
            new ControlDirectiveOptions(flags, context.Packet.Header.SequenceId, context.Packet.Header.OpCode));

    /// <summary>
    /// The exception types and stack traces, outermost first. Messages are left out on purpose: they are free text and may
    /// quote personal data.
    /// </summary>
    internal static string Describe(Exception exception)
    {
        StringBuilder description = new();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            _ = description.AppendLine(current.GetType().FullName).AppendLine(current.StackTrace);
        }

        return description.ToString();
    }
}
