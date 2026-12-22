// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Sessions;

/// <summary>
/// Coarse, non-leaking failure reason returned by identity sign-in and session authentication packets.
/// </summary>
public enum IdentityAuthFailure : byte
{
    /// <summary>Authentication succeeded.</summary>
    None = 0,

    /// <summary>The request payload failed structural validation.</summary>
    InvalidRequest = 1,

    /// <summary>No active account exists for this identity.</summary>
    NotProvisioned = 2,

    /// <summary>The supplied email or password is invalid.</summary>
    InvalidCredentials = 3,

    /// <summary>The member account is disabled or deleted.</summary>
    AccountDisabled = 4,

    /// <summary>The organization is suspended.</summary>
    OrganizationSuspended = 5,

    /// <summary>The device session token is unknown or expired.</summary>
    SessionExpired = 6,

    /// <summary>The device session was revoked or token reuse was detected.</summary>
    SessionRevoked = 7,

    /// <summary>Too many failed authentication attempts.</summary>
    RateLimited = 8,

    /// <summary>The member must change their temporary password before continuing.</summary>
    PasswordChangeRequired = 9,

    /// <summary>The caller lacks sufficient role priority to perform the requested RBAC change.</summary>
    InsufficientRolePriority = 10,
}
