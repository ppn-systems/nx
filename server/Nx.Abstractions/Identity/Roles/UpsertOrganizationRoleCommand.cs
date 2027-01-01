// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Abstractions.Identity.Roles;

/// <summary>
/// Command to create or update an organization RBAC role inside an organization.
/// </summary>
public sealed record UpsertOrganizationRoleCommand
{
    /// <summary>Canonical lowercase slug.</summary>
    public required string Slug { get; init; }

    /// <summary>Display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Numeric priority rank.</summary>
    public required short Priority { get; init; }

    /// <summary>Granted permission nodes.</summary>
    public required IReadOnlyList<string> Permissions { get; init; }

    /// <summary>Optional parent role slugs inherited by this custom role.</summary>
    public IReadOnlyList<string> Inherits { get; init; } = [];

    /// <summary>The revision of the role this change was based on; <c>0</c> says the role is new.</summary>
    public long BaseRevision { get; init; }
}
