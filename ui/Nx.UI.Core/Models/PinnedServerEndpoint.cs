// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;

namespace Nx.UI.Core.Models;

/// <summary>
/// Pinned Nalix WebSocket server endpoint ready for authentication.
/// </summary>
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Client endpoint record stores WebSocket URL string.")]
public sealed record PinnedServerEndpoint
{
    /// <summary>Canonical host identity (<c>host:port</c>).</summary>
    public required string HostKey { get; init; }

    /// <summary>Normalized WebSocket endpoint URL (<c>wss://...</c> or loopback <c>ws://...</c>).</summary>
    public required string WebSocketUrl { get; init; }

    /// <summary>Pinned 64-char hex X25519 public key.</summary>
    public required string ServerPublicKeyHex { get; init; }

    /// <summary>SSH-style <c>SHA256:...</c> fingerprint.</summary>
    public required string SshFingerprint { get; init; }
}
