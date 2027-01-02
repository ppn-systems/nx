// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Socket.Sessions;

/// <summary>Outcome class of an interactive sign-in.</summary>
public enum SessionSignInStatus
{
    /// <summary>Signed in.</summary>
    SignedIn = 0,

    /// <summary>The server rejected the credentials.</summary>
    Rejected = 1,

    /// <summary>The server could not be reached.</summary>
    Unreachable = 2,

    /// <summary>Protocol version mismatch.</summary>
    UpdateRequired = 3,

    /// <summary>Rate limited or temporarily unavailable; a rate limit is named by <see cref="SessionSignInResult.Failure"/>.</summary>
    ServerBusy = 4,

    /// <summary>The server could not prove the pinned key; no password was sent.</summary>
    ServerKeyChanged = 5,
}
