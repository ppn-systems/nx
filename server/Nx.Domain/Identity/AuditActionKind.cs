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
}
