// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.SDK.Options;
using Nx.Contracts.Common;

namespace Nx.Socket.Connection;

/// <summary>
/// Configuration for <see cref="SocketSession"/>.
/// </summary>
public sealed class SocketSessionOptions
{
    /// <summary>WebSocket endpoint URI (<c>wss://...</c> or loopback <c>ws://...</c>).</summary>
    public required Uri WebSocketUri { get; init; }

    /// <summary>Pinned 64-character hex X25519 server public key (required unless <see cref="AllowTofuProbe"/> is true).</summary>
    public string? ServerPublicKeyHex { get; init; }

    /// <summary>
    /// True only for temporary SSH-style first-connection probing to read the server's X25519 key
    /// and show a confirmation popup before pinning (<c>PersistTofuKey</c> is always <see langword="false"/>).
    /// </summary>
    public bool AllowTofuProbe { get; init; }

    /// <summary>Diagnostic client platform reported in <c>WireHello</c>.</summary>
    public ClientPlatform Platform { get; init; } = ClientPlatform.Unknown;

    /// <summary>Diagnostic client build stamp reported in <c>WireHello</c>.</summary>
    public string Build { get; init; } = ClientBuildInfo.Version;

    internal ushort? ProtocolVersionOverride { get; init; }

    /// <summary>Test-only hook invoked with the request options of each request; what it throws is the failure of that request.</summary>
    internal Action<RequestOptions>? RequestOptionsObserver { get; init; }
}
