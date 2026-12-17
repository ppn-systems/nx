// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Identity;

/// <summary>
/// Coarse, non-leaking failure reason returned by identity sign-in and session authentication packets.
/// </summary>
public enum IdentityAuthFailure : byte
{
    /// <summary>Authentication succeeded.</summary>
    None = 0,

    /// <summary>The request payload failed structural validation.</summary>
    InvalidRequest = 1,

    /// <summary>The IdP token signature, issuer, audience, or lifetime was invalid.</summary>
    InvalidToken = 2,

    /// <summary>The OIDC nonce was missing, expired, reused, or bound to another connection.</summary>
    NonceMismatch = 3,

    /// <summary>The IdP tenant or Workspace domain is not allowed for the target organization.</summary>
    TenantNotAllowed = 4,

    /// <summary>No active account or matching invite exists for this identity.</summary>
    NotProvisioned = 5,

    /// <summary>The member account is disabled or deleted.</summary>
    AccountDisabled = 6,

    /// <summary>The organization is suspended.</summary>
    OrganizationSuspended = 7,

    /// <summary>Retired wire value (formerly external server activation check).</summary>
    ServerUnactivated = 8,

    /// <summary>Retired wire value (formerly external registry availability check).</summary>
    RegistryUnavailable = 9,

    /// <summary>The device session token is unknown or expired.</summary>
    SessionExpired = 10,

    /// <summary>The device session was revoked or token reuse was detected.</summary>
    SessionRevoked = 11,

    /// <summary>Too many concurrent nonces or authentication attempts.</summary>
    RateLimited = 12,

    /// <summary>The supplied email or password is invalid.</summary>
    InvalidCredentials = 13,

    /// <summary>The member must change their temporary password before continuing.</summary>
    PasswordChangeRequired = 14,

    /// <summary>The caller lacks sufficient role priority to perform the requested RBAC change.</summary>
    InsufficientRolePriority = 15,
}
