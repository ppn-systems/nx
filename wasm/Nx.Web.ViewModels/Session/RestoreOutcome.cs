// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// Result of one attempt to resume the stored session.
/// </summary>
public enum RestoreOutcome
{
    /// <summary>The server accepted the token and returned a rotated one (now stored).</summary>
    Restored = 0,

    /// <summary>The server answered and rejected the token; the vault was cleared.</summary>
    Rejected = 1,

    /// <summary>No answer (not sent, timeout, disconnect, transient server state); the vault is untouched.</summary>
    Unreachable = 2,

    /// <summary>There is no vault entry to restore.</summary>
    NoEntry = 3,
}
