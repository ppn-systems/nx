// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Text;

namespace Nx.Web.ViewModels.Text;

/// <summary>
/// Accent- and case-insensitive text folding used by client-side search.
/// </summary>
public static class VietnameseText
{
    /// <summary>Lower-cases <paramref name="text"/> and removes diacritics (including <c>đ</c> to <c>d</c>).</summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string decomposed = text.Normalize(NormalizationForm.FormD);
        StringBuilder builder = new(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            _ = c switch
            {
                'đ' or 'Đ' => builder.Append('d'),
                _ => builder.Append(char.ToLowerInvariant(c)),
            };
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Folds and trims a search query once so it can be reused across rows with <see cref="ContainsPrefolded"/>.</summary>
    public static string FoldQuery(string? query) => Fold(query).Trim();

    /// <summary>Returns whether an already folded haystack contains an already folded query (an empty query matches everything).</summary>
    public static bool ContainsPrefolded(string? foldedHaystack, string foldedQuery)
    {
        ArgumentNullException.ThrowIfNull(foldedQuery);
        return foldedQuery.Length == 0
            || (foldedHaystack ?? string.Empty).Contains(foldedQuery, StringComparison.Ordinal);
    }

    /// <summary>Returns whether <paramref name="haystack"/> contains <paramref name="query"/> ignoring accents and case.</summary>
    public static bool ContainsFolded(string? haystack, string? query)
    {
        string foldedQuery = Fold(query).Trim();
        return foldedQuery.Length == 0
            || Fold(haystack).Contains(foldedQuery, StringComparison.Ordinal);
    }
}
