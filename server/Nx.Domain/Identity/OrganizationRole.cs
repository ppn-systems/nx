// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Identity;

/// <summary>
/// Coarse organization-level role assigned to a member.
/// </summary>
public enum OrganizationRole : short
{
    /// <summary>Restricted guest with explicit room invites only.</summary>
    Guest = 1,

    /// <summary>Standard organization member.</summary>
    Member = 2,

    /// <summary>Organization administrator.</summary>
    Admin = 3,

    /// <summary>Organization owner.</summary>
    Owner = 4,
}
