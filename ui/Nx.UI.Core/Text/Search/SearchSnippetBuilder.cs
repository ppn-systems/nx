// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Nx.UI.Core.Text.Search;

/// <summary>A message body split around the matched span so the UI can highlight it.</summary>
/// <param name="Before">Original text before the match (may start with an ellipsis).</param>
/// <param name="Match">Original (accented) text of the matched span, empty when there is no match.</param>
/// <param name="After">Original text after the match (may end with an ellipsis).</param>
public readonly record struct SearchSnippet(string Before, string Match, string After);

/// <summary>
/// Builds a short, single-line snippet around the first accent-insensitive occurrence of a search query.
/// The matched span is returned in its original spelling, so the highlight keeps the Vietnamese diacritics.
/// </summary>
public static class SearchSnippetBuilder
{
    private const string Ellipsis = "…";
    private const int MinimumBudget = 8;

    /// <summary>Builds the snippet; never throws on null or empty input.</summary>
    /// <param name="body">Message body.</param>
    /// <param name="query">Search query as typed (accents optional).</param>
    /// <param name="maxLength">Approximate maximum total length.</param>
    public static SearchSnippet Build(string? body, string? query, int maxLength = 80)
    {
        int budget = Math.Max(MinimumBudget, maxLength);
        string text = Collapse(body);
        if (text.Length == 0)
        {
            return default;
        }

        string folded = Collapse(VietnameseTextFolder.Fold(query));
        if (folded.Length == 0 || !TryLocate(text, folded, out int start, out int end))
        {
            return NoMatch(text, budget);
        }

        int matchLength = end - start;
        if (matchLength >= budget)
        {
            return new SearchSnippet(start > 0 ? Ellipsis : string.Empty, string.Concat(text.AsSpan(start, budget - 1), Ellipsis), string.Empty);
        }

        int remaining = budget - matchLength;
        int availableAfter = text.Length - end;
        int leftPreferred = Math.Min(start, remaining / 3);
        int right = Math.Min(availableAfter, remaining - leftPreferred);
        int left = Math.Min(start, remaining - right);

        string before = text.Substring(start - left, left);
        string after = text.Substring(end, right);
        if (start - left > 0)
        {
            before = Ellipsis + before;
        }

        if (end + right < text.Length)
        {
            after += Ellipsis;
        }

        return new SearchSnippet(before, text.Substring(start, matchLength), after);
    }

    private static SearchSnippet NoMatch(string text, int budget)
        => new(string.Empty, string.Empty, text.Length <= budget ? text : text[..budget] + Ellipsis);

    private static bool TryLocate(string text, string foldedQuery, out int start, out int end)
    {
        StringBuilder foldedText = new(text.Length);
        List<int> origin = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            string piece = FoldChar(text[i]);
            for (int k = 0; k < piece.Length; k++)
            {
                _ = foldedText.Append(piece[k]);
                origin.Add(i);
            }
        }

        string haystack = foldedText.ToString();
        string needle = foldedQuery;
        int at = haystack.IndexOf(needle, StringComparison.Ordinal);
        if (at < 0)
        {
            int space = needle.IndexOf(' ', StringComparison.Ordinal);
            if (space > 0)
            {
                needle = needle[..space];
                at = haystack.IndexOf(needle, StringComparison.Ordinal);
            }
        }

        if (at < 0)
        {
            start = 0;
            end = 0;
            return false;
        }

        start = origin[at];
        end = origin[at + needle.Length - 1] + 1;
        while (end < text.Length && CharUnicodeInfo.GetUnicodeCategory(text[end]) == UnicodeCategory.NonSpacingMark)
        {
            end++;
        }

        return true;
    }

    private static string FoldChar(char c)
    {
        if (char.IsWhiteSpace(c) || c is '-' or '_')
        {
            return " ";
        }

        return VietnameseTextFolder.Fold(c.ToString());
    }

    private static string Collapse(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        StringBuilder sb = new(value.Length);
        bool pendingSpace = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                _ = sb.Append(' ');
                pendingSpace = false;
            }

            _ = sb.Append(c);
        }

        return sb.ToString();
    }
}
