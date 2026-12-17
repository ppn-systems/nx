// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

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

    /// <summary>Authenticated member identifier.</summary>
    public required Guid MemberId { get; init; }

    /// <summary>Authenticated member display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Whether this scope represents the offline showcase demo.</summary>
    public bool IsShowcase { get; init; }
}
