// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Common;

namespace Nx.Socket.Session;

/// <summary>
/// Configuration for <see cref="NxSocketSession"/>.
/// </summary>
public sealed class NxSocketOptions
{
    /// <summary>WebSocket endpoint URI (<c>wss://...</c> or <c>ws://...</c>).</summary>
    public required Uri WebSocketUri { get; init; }

    /// <summary>Pinned 64-character hex X25519 server public key from discovery.</summary>
    public required string ServerPublicKeyHex { get; init; }

    /// <summary>Diagnostic client platform reported in <c>WireHello</c>.</summary>
    public ClientPlatform Platform { get; init; } = ClientPlatform.Unknown;

    /// <summary>Diagnostic client build stamp reported in <c>WireHello</c>.</summary>
    public string Build { get; init; } = "0.1.0";

    internal ushort? ProtocolVersionOverride { get; init; }
}
