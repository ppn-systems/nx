// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Extensions;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Handlers.Session;

namespace Nx.Handlers.Internal;

internal static class PacketReplies
{
    internal static async ValueTask ExecuteAuthenticatedMutationAsync<TRequest, TState>(
        IPacketContext<TRequest> context,
        ConnectionRegistry registry,
        TState state,
        Func<RequestContext, TState, CancellationToken, Task<OpStatus>> action)
        where TRequest : IPacket, IPacketStaticOpcode
    {
        CancellationToken ct = context.CancellationToken;
        if (!registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await SendMutationAsync(context.Sender, OpStatus.Unauthorized, TRequest.StaticOpCode, ct)
                .ConfigureAwait(false);
            return;
        }

        OpStatus status = await action(rc, state, ct).ConfigureAwait(false);
        await SendMutationAsync(context.Sender, status, TRequest.StaticOpCode, ct).ConfigureAwait(false);
    }

    internal static ValueTask SendMutationAsync(
        IPacketSender sender,
        OpStatus status,
        ushort requestOpCode,
        CancellationToken ct = default)
        => ReplyAsync<MutationResult, (OpStatus Status, ushort RequestOpCode)>(
            sender,
            (status, requestOpCode),
            static (result, state) =>
            {
                result.Status = state.Status;
                result.RequestOpCode = state.RequestOpCode;
            },
            ct);

    internal static ValueTask ReplyAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TPacket, TState>(
        IPacketSender sender,
        TState state,
        Action<TPacket, TState> configure,
        CancellationToken ct = default)
        where TPacket : PacketBase<TPacket>, IPacketStaticOpcode, new()
    {
        PacketScope<TPacket> lease = PacketFactory<TPacket>.Acquire();
        try
        {
            TPacket packet = lease.Value;
            configure(packet, state);
            return sender.ReplyAsync(packet, ct).DisposeOnCompletionAsync(lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }
}
