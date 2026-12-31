// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nalix.Abstractions.Security;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Roles;

/// <summary>
/// Persisted organization-scoped RBAC role definition (built-in system role or organization-admin custom role).
/// </summary>
public sealed record OrganizationRoleDefinition
{
    /// <summary>Unique role identifier.</summary>
    public required RoleId Id { get; init; }

    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Canonical lowercase slug (unique per organization).</summary>
    public required string Slug { get; init; }

    /// <summary>Human-readable display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Numeric priority rank used for anti-escalation (<c>0..255</c>).</summary>
    public required short Priority { get; init; }

    /// <summary>Coarse Nalix transport tier associated with this role.</summary>
    public required PermissionLevel AuthorityTier { get; init; }

    /// <summary>True for built-in system roles seeded per organization.</summary>
    public bool IsSystem { get; init; }

    /// <summary>Granted permission nodes and wildcards.</summary>
    public IReadOnlyList<string> Permissions { get; init; } = [];

    /// <summary>Canonical lowercase parent role slugs inherited by this role.</summary>
    public IReadOnlyList<string> Inherits { get; init; } = [];

    /// <summary>Creation timestamp (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Number raised by every write of the role. On a role handed to the store to be written it is the revision the
    /// change was based on, <c>0</c> for a creation.
    /// </summary>
    public long Revision { get; init; }
}
