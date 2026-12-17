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

    /// <summary>IdP token was invalid or expired.</summary>
    InvalidToken = 2,

    /// <summary>Nonce was missing, expired, reused, or bound to a different connection.</summary>
    NonceMismatch = 3,

    /// <summary>IdP tenant or Workspace domain is not allowed for the organization.</summary>
    TenantNotAllowed = 4,

    /// <summary>No active account or pending invite matched the identity.</summary>
    NotProvisioned = 5,

    /// <summary>Member account is disabled or deleted.</summary>
    AccountDisabled = 6,

    /// <summary>Organization is suspended.</summary>
    OrganizationSuspended = 7,

    /// <summary>Server is not activated with the tenant registry.</summary>
    ServerUnactivated = 8,

    /// <summary>Tenant registry or IdP provider was unavailable (fail-closed).</summary>
    RegistryUnavailable = 9,

    /// <summary>Device session token is unknown or expired.</summary>
    SessionExpired = 10,

    /// <summary>Device session was revoked or token reuse was detected.</summary>
    SessionRevoked = 11,

    /// <summary>Too many active nonces or failed attempts.</summary>
    RateLimited = 12,

    /// <summary>Email or password is invalid.</summary>
    InvalidCredentials = 13,

    /// <summary>Member must change their temporary password.</summary>
    PasswordChangeRequired = 14,

    /// <summary>Caller lacks sufficient RBAC priority for this operation.</summary>
    InsufficientRolePriority = 15,
}
