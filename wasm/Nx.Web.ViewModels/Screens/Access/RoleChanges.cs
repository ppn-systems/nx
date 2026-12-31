// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>What saving a draft changes.</summary>
/// <param name="Added">Permissions the role gains, own or inherited.</param>
/// <param name="Removed">Permissions it loses.</param>
/// <param name="AffectedMembers">Members holding the role or one that inherits it, or null when they could not be counted.</param>
public sealed record RoleChanges(IReadOnlyList<string> Added, IReadOnlyList<string> Removed, int? AffectedMembers)
{
    /// <summary>Gets the name before the edit, when the draft changes it.</summary>
    public string? OldName { get; init; }

    /// <summary>Gets the priority before the edit, when the draft changes it.</summary>
    public short? OldPriority { get; init; }

    /// <summary>Gets the slugs of the roles newly inherited.</summary>
    public IReadOnlyList<string> AddedParents { get; init; } = [];

    /// <summary>Gets the slugs of the roles no longer inherited.</summary>
    public IReadOnlyList<string> RemovedParents { get; init; } = [];

    /// <summary>Gets the saved entries added, filled only when they differ from <see cref="Added"/> and <see cref="Removed"/>.</summary>
    public IReadOnlyList<string> AddedEntries { get; init; } = [];

    /// <summary>Gets the saved entries removed, filled like <see cref="AddedEntries"/>.</summary>
    public IReadOnlyList<string> RemovedEntries { get; init; } = [];
}
