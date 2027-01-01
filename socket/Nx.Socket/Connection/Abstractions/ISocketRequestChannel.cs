// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Socket.Connection;

namespace Nx.Socket.Abstractions;

/// <summary>The request plumbing of <see cref="Connection.SocketSession"/> that the feature clients receive.</summary>
internal interface ISocketRequestChannel
{
    /// <summary>Sends a request and awaits its correlated response; never retried.</summary>
    ValueTask<TResponse> RequestAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
        where TResponse : class, IPacket, IPacketStaticOpcode;

    /// <summary>Sends an idempotent request; rate-limit rejections are retried within a bounded budget.</summary>
    ValueTask<TResponse> RequestIdempotentAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
        where TResponse : class, IPacket, IPacketStaticOpcode;

    /// <summary>Sends a pooled mutation request and returns the result status.</summary>
    Task<OpStatus> SendMutationAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest>(
        Action<TRequest> populate,
        CancellationToken ct,
        int timeoutMs = RequestTimeouts.Default)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new();

    /// <summary>Sends a pooled request and maps the pooled reply before it is returned to the pool.</summary>
    Task<TResult> RequestPooledAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TReply,
        TResult>(
        Action<TRequest> populate,
        Func<TReply, TResult> map,
        CancellationToken ct,
        RequestRetryMode retry = RequestRetryMode.None)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
        where TReply : class, IPacket, IPacketStaticOpcode, IDisposable;

    /// <summary>Subscribes to server push packets.</summary>
    IDisposable Subscribe<TPacket>(Action<TPacket> callback)
        where TPacket : class, IPacket, IPacketStaticOpcode;

    /// <summary>Throws <see cref="ObjectDisposedException"/> once the session is disposed.</summary>
    void ThrowIfDisposed();

    /// <summary>Records a successful sign-in; called only by the sign-in client.</summary>
    void MarkAuthenticated();
}
