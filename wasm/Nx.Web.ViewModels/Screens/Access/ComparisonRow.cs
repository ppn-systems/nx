// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>One permission across the compared roles.</summary>
/// <param name="Node">The permission.</param>
/// <param name="Cells">One cell per compared role, in column order.</param>
public sealed record ComparisonRow(string Node, IReadOnlyList<ComparisonCell> Cells);
