// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Services;

/// <summary>
/// Coarse classification of server connection / key-pinning failures.
/// </summary>
public enum ServerConnectionFailure
{
    /// <summary>No failure; server is pinned and ready for sign-in.</summary>
    None = 0,

    /// <summary>Invalid server address.</summary>
    InvalidEndpoint = 1,

    /// <summary>Non-loopback server attempted without <c>wss://</c>.</summary>
    TlsRequired = 2,

    /// <summary>Server is unknown; UI must show SSH-style TOFU fingerprint confirmation popup.</summary>
    TofuConfirmationRequired = 3,

    /// <summary>Pinned X25519 key did not match the server's cryptographic proof (possible MitM).</summary>
    HostKeyMismatch = 4,

    /// <summary>Server wire protocol version does not match client.</summary>
    ClientUpgradeRequired = 5,

    /// <summary>Transport or timeout error.</summary>
    NetworkError = 6,
}
