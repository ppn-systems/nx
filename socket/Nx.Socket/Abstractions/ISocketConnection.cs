// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Connection;

namespace Nx.Socket.Abstractions;

/// <summary>
/// Connection and <c>WireHello</c> negotiation lifecycle for an encrypted WebSocket client session.
/// </summary>
public interface ISocketConnection : IAsyncDisposable
{
    /// <summary>Gets a value indicating whether WireHello succeeded on this session.</summary>
    bool IsNegotiated { get; }

    /// <summary>Gets a value indicating whether an authenticated member session is active on this connection.</summary>
    bool IsAuthenticated { get; }

    /// <summary>Connects over WebSocket, completes the X25519 handshake, and negotiates WireHello.</summary>
    Task<WireHelloOutcome> ConnectAndNegotiateAsync(CancellationToken ct = default);

    /// <summary>
    /// Sends a ping on the negotiated connection, beside whatever else is under way, and waits for its pong.
    /// <see langword="false"/> when there is no connection or no pong came within <paramref name="limit"/>.
    /// </summary>
    Task<bool> PingAsync(TimeSpan limit, CancellationToken ct = default);
}
