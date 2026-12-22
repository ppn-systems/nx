// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Socket.Session;

/// <summary>The request plumbing of <see cref="SocketSession"/> that the feature clients receive.</summary>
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

/// <summary>Request timeouts shared by the connection and the feature clients.</summary>
internal static class RequestTimeouts
{
    public const int Default = 10_000;
    public const int SignOut = 3_000;
}

/// <summary>Retry policy applied to a request by <see cref="SocketSession"/>.</summary>
internal enum RequestRetryMode
{
    /// <summary>Fail fast on rejection; never retry.</summary>
    None,

    /// <summary>Idempotent call: SDK retries retryable rejections within a bounded budget.</summary>
    Idempotent,
}
