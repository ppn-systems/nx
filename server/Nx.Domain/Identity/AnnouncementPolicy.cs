// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Nx.Contracts.Identity.Announcements;

namespace Nx.Domain.Identity;

/// <summary>Rules for announcements to everybody in an organization.</summary>
public static class AnnouncementPolicy
{
    /// <summary>Longest title, in UTF-16 code units, after trimming.</summary>
    public const int MaxTitleLength = 120;

    /// <summary>Longest text, in UTF-16 code units, after trimming.</summary>
    public const int MaxBodyLength = 2000;

    /// <summary>Most announcements of one organization that may be active at the same moment.</summary>
    public const int MaxActive = 5;

    /// <summary>Longest time from start to end.</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(90);

    /// <summary>
    /// Normalizes and checks what an administrator wrote. A start of 0 or in the past means <paramref name="now"/>; the end
    /// must lie after the start, after <paramref name="now"/>, and at most <see cref="MaxDuration"/> after the start.
    /// </summary>
    public static bool TryCreateDraft(
        string? title,
        string? body,
        AnnouncementLevel level,
        long startsAtUnixMs,
        long endsAtUnixMs,
        DateTimeOffset now,
        [NotNullWhen(true)] out AnnouncementDraft? draft)
    {
        draft = null;
        string cleanTitle = title?.Trim() ?? string.Empty;
        string cleanBody = (body ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        if (cleanTitle.Length is 0 or > MaxTitleLength
            || cleanBody.Length > MaxBodyLength
            || level is not (AnnouncementLevel.Normal or AnnouncementLevel.Important)
            || HasControl(cleanTitle, allowLines: false)
            || HasControl(cleanBody, allowLines: true))
        {
            return false;
        }

        long nowMs = now.ToUnixTimeMilliseconds();
        long maxMs = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();
        long start = startsAtUnixMs <= nowMs ? nowMs : startsAtUnixMs;
        if (start > maxMs || endsAtUnixMs > maxMs || endsAtUnixMs <= start || endsAtUnixMs - start > (long)MaxDuration.TotalMilliseconds)
        {
            return false;
        }

        draft = new AnnouncementDraft(
            cleanTitle,
            cleanBody,
            level,
            DateTimeOffset.FromUnixTimeMilliseconds(start),
            DateTimeOffset.FromUnixTimeMilliseconds(endsAtUnixMs));
        return true;
    }

    /// <summary>
    /// Whether adding one announcement running from <paramref name="start"/> to <paramref name="end"/> would make more than
    /// <see cref="MaxActive"/> active at some moment, given the <paramref name="others"/> that are not withdrawn.
    /// </summary>
    public static bool ExceedsActiveLimit(DateTimeOffset start, DateTimeOffset end, IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)> others)
    {
        ArgumentNullException.ThrowIfNull(others);

        // The number active only rises at a start, so the starts inside the new window are the moments to look at.
        if (ActiveAt(start, others) >= MaxActive)
        {
            return true;
        }

        for (int i = 0; i < others.Count; i++)
        {
            DateTimeOffset moment = others[i].Start;
            if (moment > start && moment < end && ActiveAt(moment, others) >= MaxActive)
            {
                return true;
            }
        }

        return false;
    }

    private static int ActiveAt(DateTimeOffset moment, IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)> others)
    {
        int count = 0;
        for (int i = 0; i < others.Count; i++)
        {
            if (others[i].Start <= moment && others[i].End > moment)
            {
                count++;
            }
        }

        return count;
    }

    private static bool HasControl(string text, bool allowLines)
    {
        foreach (char c in text)
        {
            if (allowLines && c is '\n' or '\t')
            {
                continue;
            }

            if (char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                return true;
            }
        }

        return false;
    }
}
