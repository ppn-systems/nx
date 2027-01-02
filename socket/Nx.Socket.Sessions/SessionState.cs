// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Socket.Sessions;

/// <summary>Lifecycle state of a session.</summary>
public enum SessionState
{
    /// <summary>No session.</summary>
    SignedOut = 0,

    /// <summary>Authenticated on a live connection.</summary>
    Connected = 1,

    /// <summary>Restoring or re-establishing the connection.</summary>
    Reconnecting = 2,

    /// <summary>
    /// The server could not prove the pinned key. Attempts go on as for <see cref="Reconnecting"/>, and nothing is sent
    /// to it; the state holds until a server proves the key.
    /// </summary>
    ServerKeyChanged = 3,
}
