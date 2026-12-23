// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens;

/// <summary>What saving a draft changes.</summary>
/// <param name="Added">Permissions the role gains, own or inherited.</param>
/// <param name="Removed">Permissions it loses.</param>
/// <param name="AffectedMembers">Members holding the role or one that inherits it, or null when they could not be counted.</param>
public sealed record RoleChanges(IReadOnlyList<string> Added, IReadOnlyList<string> Removed, int? AffectedMembers);
