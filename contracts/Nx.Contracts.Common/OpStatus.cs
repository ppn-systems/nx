// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Common;

/// <summary>
/// Canonical outcome status carried by <see cref="MutationResult"/> across all modules.
/// Values are stable and ascending so the wire format stays additive: append, never renumber.
/// </summary>
public enum OpStatus : byte
{
    /// <summary>The operation succeeded.</summary>
    Ok = 0,

    /// <summary>Caller is not authenticated or session expired.</summary>
    Unauthorized = 1,

    /// <summary>Caller lacks permission or organization scope mismatch.</summary>
    Forbidden = 2,

    /// <summary>Requested entity was not found in the caller's organization.</summary>
    NotFound = 3,

    /// <summary>Request payload failed validation.</summary>
    Invalid = 4,

    /// <summary>Target is in a conflicting state or violates a uniqueness constraint.</summary>
    Conflict = 5,

    /// <summary>Rate limit exceeded; retry later.</summary>
    RateLimited = 6,

    /// <summary>Required dependency or registry is temporarily unavailable; retry later.</summary>
    Unavailable = 7,

    /// <summary>Unexpected internal server fault handled by the fault middleware.</summary>
    Fault = 8,

    /// <summary>The target was changed since the caller read it; read again and retry by hand.</summary>
    Stale = 9,
}
