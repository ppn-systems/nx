// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>Whether one compared role holds one permission.</summary>
public enum ComparisonCell
{
    /// <summary>The role does not hold it.</summary>
    None,

    /// <summary>The role names it itself.</summary>
    Own,

    /// <summary>The role gets it from a parent.</summary>
    Inherited,
}
