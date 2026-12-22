// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common.Server;

namespace Nx.Socket.Trust;

/// <summary>
/// Result of probing a Nalix WebSocket endpoint before sign-in.
/// </summary>
public sealed record ServerProbeOutcome
{
    /// <summary>Probe classification.</summary>
    public required ServerProbeStatus Status { get; init; }

    /// <summary>Normalized WebSocket endpoint URI.</summary>
    public Uri? WebSocketUri { get; init; }

    /// <summary>Canonical <c>host:port</c> key used in the known-hosts store.</summary>
    public string HostKey { get; init; } = string.Empty;

    /// <summary>Server X25519 public key (64 hex chars).</summary>
    public string ServerPublicKeyHex { get; init; } = string.Empty;

    /// <summary>Required protocol version when <see cref="Status"/> is <see cref="ServerProbeStatus.ProtocolVersionMismatch"/>.</summary>
    public ushort RequiredProtocolVersion { get; init; }

    /// <summary>Diagnostic detail on failure.</summary>
    public string Detail { get; init; } = string.Empty;
}
