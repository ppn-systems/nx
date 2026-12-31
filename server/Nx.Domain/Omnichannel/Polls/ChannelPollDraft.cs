// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Nx.Domain.Omnichannel.Polls;

/// <summary>A new poll as an agent typed it, cleaned and checked.</summary>
public sealed record ChannelPollDraft(string Question, IReadOnlyList<string> Options)
{
    /// <summary>Longest question.</summary>
    public const int MaxQuestionLength = 300;

    /// <summary>Fewest options.</summary>
    public const int MinOptions = 2;

    /// <summary>Most options.</summary>
    public const int MaxOptions = 10;

    /// <summary>Longest option.</summary>
    public const int MaxOptionLength = 120;

    /// <summary>Cleans and checks a draft: control characters become spaces and the ends are trimmed.</summary>
    /// <param name="question">The typed question.</param>
    /// <param name="options">The typed options.</param>
    /// <param name="draft">The draft to send.</param>
    /// <returns>Whether it may be sent.</returns>
    public static bool TryCreate(string? question, IReadOnlyList<string>? options, [NotNullWhen(true)] out ChannelPollDraft? draft)
    {
        draft = null;
        string asked = Clean(question);
        if (asked.Length is 0 or > MaxQuestionLength || options is null || options.Count is < MinOptions or > MaxOptions)
        {
            return false;
        }

        string[] cleaned = new string[options.Count];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < options.Count; i++)
        {
            cleaned[i] = Clean(options[i]);
            if (cleaned[i].Length is 0 or > MaxOptionLength || !seen.Add(cleaned[i]))
            {
                return false;
            }
        }

        draft = new ChannelPollDraft(asked, cleaned);
        return true;
    }

    private static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return string.Create(text.Length, text, static (span, source) =>
        {
            for (int i = 0; i < source.Length; i++)
            {
                span[i] = char.IsControl(source[i]) ? ' ' : source[i];
            }
        }).Trim();
    }
}
