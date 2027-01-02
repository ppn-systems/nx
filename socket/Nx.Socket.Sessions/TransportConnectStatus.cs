// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Socket.Sessions;

/// <summary>Result of connecting a transport.</summary>
public enum TransportConnectStatus
{
    /// <summary>Connected and hello accepted.</summary>
    Connected = 0,

    /// <summary>The server could not be reached.</summary>
    Unreachable = 1,

    /// <summary>The server requires a different wire protocol version.</summary>
    VersionMismatch = 2,

    /// <summary>The server that answered could not prove the pinned key.</summary>
    ServerKeyMismatch = 3,

    /// <summary>The server proved the pinned key, then refused or did not answer the hello.</summary>
    ProvedUnanswered = 4,
}
