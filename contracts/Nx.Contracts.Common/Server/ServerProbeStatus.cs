// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Common.Server;

/// <summary>
/// Outcome status of probing a Nalix WebSocket server with optional TOFU key discovery.
/// </summary>
public enum ServerProbeStatus : byte
{
    /// <summary>Server already had a pinned key in the known-hosts store and passed handshake + <c>WireHello</c>.</summary>
    TrustedPinned = 0,

    /// <summary>Unknown host probed via Nalix TOFU; awaiting explicit user confirmation of the server X25519 key.</summary>
    TofuConfirmationRequired = 1,

    /// <summary>Server presented a different X25519 key than the pinned key (possible MitM).</summary>
    HostKeyMismatch = 2,

    /// <summary>The entered address is invalid.</summary>
    InvalidEndpoint = 3,

    /// <summary>Plaintext <c>ws://</c> was rejected for a non-loopback host.</summary>
    TlsRequired = 4,

    /// <summary>Server <c>WireProtocol.Version</c> does not match the client.</summary>
    ProtocolVersionMismatch = 5,

    /// <summary>Server could not be reached or timed out.</summary>
    NetworkError = 6,
}
