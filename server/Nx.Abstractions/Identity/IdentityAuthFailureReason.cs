// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Identity;

/// <summary>
/// Domain-level outcome reason for identity sign-in and session authentication.
/// </summary>
public enum IdentityAuthFailureReason
{
    /// <summary>Authentication succeeded.</summary>
    None = 0,

    /// <summary>Request payload was invalid.</summary>
    InvalidRequest = 1,

    /// <summary>No active account matched the identity.</summary>
    NotProvisioned = 2,

    /// <summary>Email or password is invalid.</summary>
    InvalidCredentials = 3,

    /// <summary>Member account is disabled or deleted.</summary>
    AccountDisabled = 4,

    /// <summary>Organization is suspended.</summary>
    OrganizationSuspended = 5,

    /// <summary>Device session token is unknown or expired.</summary>
    SessionExpired = 6,

    /// <summary>Device session was revoked or token reuse was detected.</summary>
    SessionRevoked = 7,

    /// <summary>Too many failed authentication attempts.</summary>
    RateLimited = 8,

    /// <summary>Member must change their temporary password.</summary>
    PasswordChangeRequired = 9,

    /// <summary>Caller lacks sufficient RBAC priority for this operation.</summary>
    InsufficientRolePriority = 10,
}
