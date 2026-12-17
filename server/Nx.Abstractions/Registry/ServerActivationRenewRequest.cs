// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Registry;

/// <summary>
/// Request payload for renewing an existing tenant registry server activation.
/// </summary>
public sealed record ServerActivationRenewRequest
{
    /// <summary>Activated server identifier.</summary>
    public required string ServerId { get; init; }

    /// <summary>Hex-encoded 32-byte X25519 server public key.</summary>
    public required string ServerX25519PublicKeyHex { get; init; }

    /// <summary>Current wire protocol version.</summary>
    public required ushort WireProtocolVersion { get; init; }
}
