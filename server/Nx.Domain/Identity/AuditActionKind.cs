// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Identity;

/// <summary>
/// Append-only audit action recorded for identity and session lifecycle events.
/// </summary>
public enum AuditActionKind : short
{
    /// <summary>An existing bound member completed sign-in.</summary>
    SignInSucceeded = 1,

    /// <summary>An invited member bound their first external IdP identity.</summary>
    InviteBound = 2,

    /// <summary>One or more device sessions were revoked.</summary>
    SessionRevoked = 3,

    /// <summary>Retired token reuse was detected and triggered session revocation.</summary>
    TokenReuseDetected = 4,

    /// <summary>A member account was disabled or observed disabled.</summary>
    AccountDisabled = 5,

    /// <summary>A pre-provisioned member completed password sign-in.</summary>
    PasswordSignInSucceeded = 6,

    /// <summary>A member changed their own password.</summary>
    PasswordChanged = 7,

    /// <summary>An organization administrator pre-provisioned a member account.</summary>
    MemberProvisioned = 8,

    /// <summary>An organization administrator created or updated a custom RBAC role.</summary>
    CustomRoleUpserted = 9,

    /// <summary>An organization administrator deleted a custom RBAC role.</summary>
    CustomRoleDeleted = 10,

    /// <summary>An organization administrator updated a member's assigned RBAC roles.</summary>
    MemberRolesUpdated = 11,

    /// <summary>An organization and initial owner were bootstrapped on the server.</summary>
    OrganizationBootstrapped = 12,
}
