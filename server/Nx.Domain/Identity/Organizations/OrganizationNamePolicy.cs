// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Nx.Domain.Identity.Organizations;

/// <summary>Rules for the display name of an organization.</summary>
public static class OrganizationNamePolicy
{
    /// <summary>Longest name, in UTF-16 code units, after trimming.</summary>
    public const int MaxLength = 120;

    /// <summary>
    /// Trims <paramref name="raw"/> and accepts 1 to <see cref="MaxLength"/> code units with at least one letter, digit,
    /// punctuation mark or symbol, and without control, format, line or paragraph separator characters or unpaired
    /// surrogates.
    /// </summary>
    public static bool TryNormalize(string? raw, [NotNullWhen(true)] out string? name)
    {
        name = null;
        string trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > MaxLength)
        {
            return false;
        }

        bool visible = false;
        for (int i = 0; i < trimmed.Length;)
        {
            if (!Rune.TryGetRuneAt(trimmed, i, out Rune rune)
                || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
                    or UnicodeCategory.Format
                    or UnicodeCategory.LineSeparator
                    or UnicodeCategory.ParagraphSeparator)
            {
                return false;
            }

            visible |= Rune.IsLetterOrDigit(rune) || Rune.IsNumber(rune) || Rune.IsPunctuation(rune) || Rune.IsSymbol(rune);
            i += rune.Utf16SequenceLength;
        }

        name = visible ? trimmed : null;
        return visible;
    }
}
