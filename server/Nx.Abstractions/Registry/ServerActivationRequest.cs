// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace Nx.Abstractions.Registry;

/// <summary>
/// Request payload for activating an Nx server instance with the tenant registry.
/// </summary>
public sealed record ServerActivationRequest
{
    /// <summary>One-time activation code issued by the tenant registry.</summary>
    public required string ActivationCode { get; init; }

    /// <summary>Hex-encoded 32-byte X25519 server public key.</summary>
    public required string ServerX25519PublicKeyHex { get; init; }

    /// <summary>Public DNS hostname for the server.</summary>
    public required string PublicHostname { get; init; }

    /// <summary>Realtime WebSocket endpoint URLs advertised by the server.</summary>
    public required IReadOnlyList<string> RealtimeEndpoints { get; init; }

    /// <summary>Nx server software version.</summary>
    public required string NxVersion { get; init; }

    /// <summary>Wire protocol version supported by the server.</summary>
    public required ushort WireProtocolVersion { get; init; }
}
