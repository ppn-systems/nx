// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Permission nodes sharing the text before the first dot.
/// </summary>
/// <param name="Prefix">Group name (text before the first dot).</param>
/// <param name="Nodes">Sorted node strings of the group.</param>
public sealed record PermissionGroup(string Prefix, IReadOnlyList<string> Nodes);
