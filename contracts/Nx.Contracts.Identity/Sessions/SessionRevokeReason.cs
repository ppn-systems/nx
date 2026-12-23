// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Sessions;

/// <summary>
/// Reason a device session was revoked on the server.
/// </summary>
public enum SessionRevokeReason : byte
{
    /// <summary>The user signed out explicitly.</summary>
    UserSignOut = 1,

    /// <summary>The session was revoked from another device or by an organization admin.</summary>
    AdminRevoked = 2,

    /// <summary>The member account was disabled or deprovisioned.</summary>
    AccountDisabled = 3,

    /// <summary>The organization was suspended.</summary>
    OrganizationSuspended = 4,

    /// <summary>A retired session token was presented after rotation (possible theft).</summary>
    TokenReuseDetected = 5,

    /// <summary>Privileged role downgrade requires re-authentication.</summary>
    RoleChanged = 6,

    /// <summary>The member's personal data was erased.</summary>
    MemberErased = 7,

    /// <summary>The member signed in on another device while at the organization's device limit.</summary>
    DeviceLimit = 8,
}
