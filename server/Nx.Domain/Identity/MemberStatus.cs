// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Identity;

/// <summary>
/// Provisioning lifecycle state of a member inside an organization.
/// </summary>
public enum MemberStatus : short
{
    /// <summary>Account created by an org admin and awaiting first IdP sign-in binding.</summary>
    Invited = 1,

    /// <summary>Member has bound an external identity and may sign in.</summary>
    Active = 2,

    /// <summary>Member is disabled; all sessions are revoked.</summary>
    Disabled = 3,

    /// <summary>Member is soft-deleted / tombstoned.</summary>
    Deleted = 4,
}
