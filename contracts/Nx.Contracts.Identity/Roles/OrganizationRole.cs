// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Roles;

/// <summary>
/// Wire representation of a member's organization-level role.
/// </summary>
public enum OrganizationRole : byte
{
    /// <summary>Restricted guest member with explicit room access only.</summary>
    Guest = 1,

    /// <summary>Standard organization member.</summary>
    Member = 2,

    /// <summary>Organization administrator.</summary>
    Admin = 3,

    /// <summary>Organization owner.</summary>
    Owner = 4,
}
