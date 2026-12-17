// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Text;

namespace Nx.UI.Core.Text;

/// <summary>
/// Vietnamese-aware text normalization, diacritic folding, and avatar initials extraction.
/// </summary>
public static class VietnameseTextFolder
{
    /// <summary>
    /// Folds Vietnamese and Latin diacritics (<c>đ/Đ</c> → <c>d</c>, strips combining marks) and lowercases
    /// using invariant culture for diacritic-insensitive search and mention filtering.
    /// </summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string decomposed = text.Normalize(NormalizationForm.FormD);
        StringBuilder builder = new(decomposed.Length);

        for (int i = 0; i < decomposed.Length; i++)
        {
            char ch = decomposed[i];
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            char mapped = ch switch
            {
                'đ' => 'd',
                'Đ' => 'D',
                '-' or '_' => ' ',
                _ => ch,
            };
            _ = builder.Append(char.ToLowerInvariant(mapped));
        }

        return builder.ToString().Trim();
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="haystack"/> contains <paramref name="needle"/>
    /// ignoring Vietnamese diacritics and case.
    /// </summary>
    public static bool ContainsFolded(string? haystack, string? needle)
    {
        if (string.IsNullOrWhiteSpace(needle))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(haystack))
        {
            return false;
        }

        string foldedHaystack = Fold(haystack);
        string foldedNeedle = Fold(needle);
        return foldedHaystack.Contains(foldedNeedle, StringComparison.Ordinal);
    }

    /// <summary>
    /// Normalizes outbound message text to Unicode NFC while preserving internal newlines.
    /// </summary>
    public static string NormalizeForSend(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        return text.Trim().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Extracts up to two uppercase initials for avatar circles from a person or channel name.
    /// </summary>
    public static string ExtractInitials(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return "NX";
        }

        string[] parts = displayName
            .Trim()
            .TrimStart('#', '@')
            .Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0)
        {
            return "NX";
        }

        if (parts.Length == 1)
        {
            string word = parts[0];
            return word.Length >= 2
                ? string.Concat(char.ToUpperInvariant(word[0]), char.ToUpperInvariant(word[1]))
                : char.ToUpperInvariant(word[0]).ToString();
        }

        char first = char.ToUpperInvariant(parts[^2][0]);
        char last = char.ToUpperInvariant(parts[^1][0]);
        return string.Concat(first, last);
    }
}
