// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>How a role holds one permission.</summary>
/// <param name="Own">The role names it itself (directly or with a combined entry).</param>
/// <param name="InheritedFrom">Slug of the parent it comes from, or null when <paramref name="Own"/>.</param>
public sealed record PermissionSource(bool Own, string? InheritedFrom);
