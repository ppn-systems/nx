// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;

namespace Nx.UI.Core.Text.Search;

/// <summary>
/// Keeps the folded form of each string a search looks through, for as long as that string itself is held, so that the
/// next letter typed folds nothing again.
/// </summary>
public sealed class FoldedTextCache
{
    private readonly ConditionalWeakTable<string, string> _folded = [];

    /// <summary><see cref="VietnameseTextFolder.ContainsPrefolded"/> over the kept folded form.</summary>
    public bool ContainsPrefolded(string? haystack, string foldedNeedle)
    {
        ArgumentNullException.ThrowIfNull(foldedNeedle);
        return foldedNeedle.Length == 0
            || (!string.IsNullOrWhiteSpace(haystack)
                && _folded.GetValue(haystack, VietnameseTextFolder.Fold).Contains(foldedNeedle, StringComparison.Ordinal));
    }
}
