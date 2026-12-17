// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Identity;

/// <summary>
/// Outcome status of a session revocation or sign-out request.
/// </summary>
public enum RevokeSessionStatus
{
    /// <summary>The target session was revoked.</summary>
    Revoked = 0,

    /// <summary>Caller lacks permission to revoke the target member's session.</summary>
    Forbidden = 1,

    /// <summary>Target session was not found in the caller's organization.</summary>
    NotFound = 2,
}
