// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Nx.Server.TestDoubles;

/// <summary>String-only helpers for asserting that log text carries no phone-like digit runs.</summary>
public static class LogPrivacy
{
    private const string Placeholder = "<id>";

    private static readonly Regex s_guidPattern = new(
        "(?<![0-9a-fA-F])[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}(?![0-9a-fA-F])",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex s_guidNPattern = new(
        "(?<![0-9a-fA-F])[0-9a-fA-F]{32}(?![0-9a-fA-F])",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>Replaces every canonical (<c>D</c>) and 32-hex (<c>N</c>) GUID with the placeholder <c>&lt;id&gt;</c>.</summary>
    /// <param name="text">The log text.</param>
    /// <returns>The text with identifiers replaced by a placeholder that keeps neighbouring digit runs apart.</returns>
    public static string StripIdentifiers(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string withoutD = s_guidPattern.Replace(text, Placeholder);
        return s_guidNPattern.Replace(withoutD, Placeholder);
    }

    /// <summary>Determines whether the text, after identifiers are stripped, holds a run of ASCII digits.</summary>
    /// <param name="text">The log text.</param>
    /// <param name="minimumLength">The minimum run length that counts; at least 1.</param>
    /// <returns><see langword="true"/> when a run of <paramref name="minimumLength"/> or more digits exists.</returns>
    public static bool ContainsDigitRun(string text, int minimumLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumLength, 1);
        string stripped = StripIdentifiers(text);
        int run = 0;
        foreach (char c in stripped)
        {
            if (c is >= '0' and <= '9')
            {
                run++;
                if (run >= minimumLength)
                {
                    return true;
                }
            }
            else
            {
                run = 0;
            }
        }

        return false;
    }

    /// <summary>Returns only the ASCII decimal digits of the text.</summary>
    /// <param name="text">The input text.</param>
    /// <returns>The digits <c>0-9</c> in their original order.</returns>
    public static string DigitsOnly(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StringBuilder builder = new(text.Length);
        foreach (char c in text)
        {
            if (c is >= '0' and <= '9')
            {
                _ = builder.Append(c);
            }
        }

        return builder.ToString();
    }
}
