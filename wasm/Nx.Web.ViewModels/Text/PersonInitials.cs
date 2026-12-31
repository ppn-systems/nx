// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Web.ViewModels.Text;

/// <summary>What stands in the circle of somebody who has no picture.</summary>
public static class PersonInitials
{
    /// <summary>
    /// Gets the first character of the first and of the last word of <paramref name="name"/>, upper-case; <c>?</c> when
    /// blank. A character is what a reader sees as one: an emoji or a combining sequence stays whole.
    /// </summary>
    public static string Of(string? name)
    {
        string[] words = (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return "?";
        }

        string first = First(words[0]);
        return words.Length == 1 ? first : first + First(words[^1]);
    }

    private static string First(string word) => StringInfo.GetNextTextElement(word).ToUpperInvariant();
}
