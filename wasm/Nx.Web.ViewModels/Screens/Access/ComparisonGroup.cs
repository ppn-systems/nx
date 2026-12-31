// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>Comparison rows under one heading.</summary>
/// <param name="Key">Heading key.</param>
/// <param name="Rows">The rows.</param>
public sealed record ComparisonGroup(string Key, IReadOnlyList<ComparisonRow> Rows)
{
    /// <summary>Gets the resource key of the heading.</summary>
    public string TitleKey => "Perm_Group_" + this.Key;
}
