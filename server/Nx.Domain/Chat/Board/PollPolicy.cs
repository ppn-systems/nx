// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nx.Domain.Chat.Board;

/// <summary>Limits and rules of a poll.</summary>
public static class PollPolicy
{
    /// <summary>Longest question, after trimming.</summary>
    public const int MaxQuestionLength = 300;

    /// <summary>Fewest options.</summary>
    public const int MinOptions = 2;

    /// <summary>Most options.</summary>
    public const int MaxOptions = 10;

    /// <summary>Longest option, after trimming.</summary>
    public const int MaxOptionLength = 120;

    /// <summary>Page size bound of the voter list.</summary>
    public const int MaxVoterPage = 50;

    /// <summary>Furthest end time from now.</summary>
    public static TimeSpan MaxDuration => TimeSpan.FromDays(365);

    /// <summary>
    /// Trims and checks what a poll is created from. The end time may lie in the past here: the append refuses that after it
    /// looked for an earlier send of the same poll, so that a late retry still answers with the first message.
    /// </summary>
    public static bool TryCreate(
        string? question,
        IReadOnlyList<string>? options,
        bool multiple,
        bool anonymous,
        long closesAtUnixMs,
        DateTimeOffset nowUtc,
        out string trimmedQuestion,
        out PollDraft? draft)
    {
        draft = null;
        trimmedQuestion = question?.Trim() ?? string.Empty;
        if (trimmedQuestion.Length is 0 or > MaxQuestionLength
            || options is null
            || options.Count is < MinOptions or > MaxOptions
            || closesAtUnixMs < 0
            || closesAtUnixMs > (nowUtc + MaxDuration).ToUnixTimeMilliseconds())
        {
            return false;
        }

        string[] trimmed = new string[options.Count];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < trimmed.Length; i++)
        {
            trimmed[i] = options[i]?.Trim() ?? string.Empty;
            if (trimmed[i].Length is 0 or > MaxOptionLength || !seen.Add(trimmed[i]))
            {
                return false;
            }
        }

        DateTimeOffset? closesAt = closesAtUnixMs == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(closesAtUnixMs);
        draft = new PollDraft(trimmed, multiple, anonymous, closesAt);
        return true;
    }

    /// <summary>Whether <paramref name="mask"/> picks only existing options, and at most one of a single choice. Zero withdraws.</summary>
    public static bool IsValidMask(int mask, int optionCount, bool multiple)
        => mask >= 0
            && mask >> optionCount == 0
            && (multiple || BitOperations.PopCount((uint)mask) <= 1);

    /// <summary>Whether the poll takes no more votes: it was closed, or its end time has passed.</summary>
    public static bool IsClosed(DateTimeOffset? closedAt, DateTimeOffset? closesAt, DateTimeOffset nowUtc)
        => closedAt is not null || (closesAt is { } end && end <= nowUtc);
}
