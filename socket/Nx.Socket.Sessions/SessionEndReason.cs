// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Socket.Sessions;

/// <summary>Why a session was ended by the server side.</summary>
public enum SessionEndReason
{
    /// <summary>A revocation push arrived.</summary>
    Revoked = 0,

    /// <summary>The server rejected the stored token (or it was missing).</summary>
    Rejected = 1,
}
