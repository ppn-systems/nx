// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Socket.Discovery;

/// <summary>
/// Outcome codes returned by <see cref="ServerDiscoveryClient"/>.
/// </summary>
public enum DiscoveryError : byte
{
    /// <summary>Discovery succeeded and the document passed all validation checks.</summary>
    None = 0,

    /// <summary>The supplied server URL is malformed.</summary>
    InvalidServerUrl = 1,

    /// <summary>The server URL or returned WebSocket URL uses an insecure scheme in production mode.</summary>
    InsecureSchemeRejected = 2,

    /// <summary>The HTTP request to <c>/.well-known/nx-chat</c> failed or returned a non-success status code.</summary>
    HttpFailure = 3,

    /// <summary>The discovery JSON could not be parsed or is missing required fields.</summary>
    MalformedDocument = 4,

    /// <summary>The server has no tenant registry activation proof token.</summary>
    MissingActivationProof = 5,

    /// <summary>The server public key is missing or not a valid 64-character hex X25519 key.</summary>
    InvalidPublicKey = 6,

    /// <summary>The server requires a different <c>WireProtocol.Version</c>.</summary>
    ProtocolVersionMismatch = 7,

    /// <summary>The server activation proof failed ECDSA P-256 signature or field verification.</summary>
    UntrustedActivationProof = 8,
}
