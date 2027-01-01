// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Common;

/// <summary>How many rows a list has, counted up to a cap.</summary>
/// <param name="Total">The count, at most the cap.</param>
/// <param name="IsMore">Whether more match.</param>
public readonly record struct PageTotal(int Total, bool IsMore)
{
    /// <summary>How far the rows of a numbered list are counted.</summary>
    public const int Cap = PageWindow.RowCap;

    /// <summary>Reads a count that stopped one behind <paramref name="cap"/>.</summary>
    public static PageTotal Of(long counted, int cap = Cap) => new((int)Math.Min(counted, cap), counted > cap);
}
