// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Text.Search;

/// <summary>
/// A search query folded once (Vietnamese diacritics and case removed) so a list filter can test many candidates
/// without re-folding the same needle per row. The default value is a blank query that matches everything.
/// </summary>
public readonly struct FoldedQuery
{
    private readonly bool _hasNeedle;
    private readonly string? _folded;

    private FoldedQuery(string folded)
    {
        _hasNeedle = true;
        _folded = folded;
    }

    /// <summary>Folds <paramref name="needle"/> once; a null, empty or whitespace needle yields a match-everything query.</summary>
    public static FoldedQuery Create(string? needle)
        => string.IsNullOrWhiteSpace(needle) ? default : new FoldedQuery(VietnameseTextFolder.Fold(needle));

    /// <summary>
    /// Returns <see langword="true"/> for a blank query; otherwise <see langword="false"/> for a blank
    /// <paramref name="haystack"/>, else whether the folded haystack contains the folded needle.
    /// </summary>
    public bool Matches(string? haystack)
    {
        if (!_hasNeedle)
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(haystack)
            && VietnameseTextFolder.ContainsPrefolded(haystack, _folded!);
    }
}
