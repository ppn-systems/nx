// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.UI.Core.Models;

/// <summary>
/// Signed-in account descriptor bound to a verified server and organization scope.
/// </summary>
public sealed record ServerAccountDescriptor
{
    /// <summary>Deterministic isolated scope key.</summary>
    public required string ScopeKey { get; init; }

    /// <summary>Pinned Nalix WebSocket server endpoint.</summary>
    public required PinnedServerEndpoint Server { get; init; }

    /// <summary>Authenticated organization identifier.</summary>
    public required Guid OrganizationId { get; init; }

    /// <summary>Organization display name.</summary>
    public required string OrganizationName { get; init; }

    /// <summary>The storage object of the organization's logo; empty when it has none.</summary>
    public Guid OrganizationLogoObjectId { get; init; }

    /// <summary>Organization slug used for sign-in prefill.</summary>
    public string OrganizationSlug { get; init; } = string.Empty;

    /// <summary>Authenticated member identifier.</summary>
    public required Guid MemberId { get; init; }

    /// <summary>Authenticated member display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Signed-in member email address.</summary>
    public string Email { get; init; } = string.Empty;

    /// <summary>
    /// Flattened permission nodes granted at sign-in. Empty means nothing is granted (fail closed).
    /// </summary>
    public IReadOnlySet<string> EffectivePermissions { get; init; } = new HashSet<string>();

    /// <summary>
    /// Server-computed organization Admin/Owner flag. False means not an organization administrator (fail closed);
    /// the client never derives it from role slugs.
    /// </summary>
    public bool IsOrganizationAdmin { get; init; }
}
