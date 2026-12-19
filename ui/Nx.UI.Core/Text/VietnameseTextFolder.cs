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

        if (TryFoldAscii(text, out string? ascii))
        {
            return ascii;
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

        if (string.IsNullOrWhiteSpace(haystack))
        {
            return false;
        }

        return ContainsPrefolded(haystack, Fold(needle));
    }

    /// <summary>
    /// Returns <see langword="true"/> when the folded <paramref name="haystack"/> contains an already folded needle.
    /// Lets callers fold a query once instead of once per candidate.
    /// </summary>
    public static bool ContainsPrefolded(string? haystack, string foldedNeedle)
    {
        ArgumentNullException.ThrowIfNull(foldedNeedle);
        return foldedNeedle.Length == 0
            || (!string.IsNullOrWhiteSpace(haystack) && Fold(haystack).Contains(foldedNeedle, StringComparison.Ordinal));
    }

    private static bool TryFoldAscii(string text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? folded)
    {
        bool needsRewrite = char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]);
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch >= 0x80)
            {
                folded = null;
                return false;
            }

            if ((ch >= 'A' && ch <= 'Z') || ch == '-' || ch == '_')
            {
                needsRewrite = true;
            }
        }

        if (!needsRewrite)
        {
            folded = text;
            return true;
        }

        folded = string.Create(text.Length, text, static (span, source) =>
        {
            for (int i = 0; i < span.Length; i++)
            {
                char ch = source[i];
                span[i] = ch switch
                {
                    '-' or '_' => ' ',
                    >= 'A' and <= 'Z' => (char)(ch + 32),
                    _ => ch,
                };
            }
        }).Trim();
        return true;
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
