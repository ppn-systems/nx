// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Identity;

/// <summary>
/// Domain reason a device session was revoked.
/// </summary>
public enum SessionRevokeReason : short
{
    /// <summary>Member signed out explicitly.</summary>
    UserSignOut = 1,

    /// <summary>Session revoked by another device or an organization administrator.</summary>
    AdminRevoked = 2,

    /// <summary>Member account was disabled or deleted.</summary>
    AccountDisabled = 3,

    /// <summary>Organization was suspended.</summary>
    OrganizationSuspended = 4,

    /// <summary>Retired session token reuse was detected after rotation.</summary>
    TokenReuseDetected = 5,

    /// <summary>Member role downgrade requires re-authentication.</summary>
    RoleChanged = 6,
}
