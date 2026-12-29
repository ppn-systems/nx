// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.FollowUps;

namespace Nx.Domain.Omnichannel.FollowUps;

/// <summary>What a follow-up may hold.</summary>
public static class FollowUpRules
{
    /// <summary>Maximum characters of a note, after trimming.</summary>
    public const int NoteMaxLength = 200;

    /// <summary>How many finished follow-ups a read returns.</summary>
    public const int FinishedLimit = 20;

    /// <summary>How far ahead a follow-up may be due.</summary>
    public const int MaxYearsAhead = 2;

    /// <summary>
    /// Whether <paramref name="input"/> may be stored at <paramref name="now"/>: a known kind, a note within
    /// <see cref="NoteMaxLength"/> and a due time from now to <see cref="MaxYearsAhead"/> years ahead. The note is trimmed
    /// and the due time is built from the client's milliseconds.
    /// </summary>
    public static bool TryCreate(
        FollowUpKind kind,
        string? note,
        long dueAtUnixMs,
        Guid memberId,
        DateTimeOffset now,
        out FollowUpInput input)
    {
        string trimmed = (note ?? string.Empty).Trim();
        input = default;
        if (!Enum.IsDefined(kind)
            || trimmed.Length > NoteMaxLength
            || dueAtUnixMs < now.ToUnixTimeMilliseconds()
            || dueAtUnixMs > now.AddYears(MaxYearsAhead).ToUnixTimeMilliseconds())
        {
            return false;
        }

        input = new FollowUpInput(kind, trimmed, DateTimeOffset.FromUnixTimeMilliseconds(dueAtUnixMs), memberId);
        return true;
    }
}

/// <summary>A follow-up to store, already checked by <see cref="FollowUpRules.TryCreate"/>.</summary>
/// <param name="Kind">What the agent means to do.</param>
/// <param name="Note">The trimmed note.</param>
/// <param name="DueAt">The due time.</param>
/// <param name="MemberId">The member it is for.</param>
public readonly record struct FollowUpInput(FollowUpKind Kind, string Note, DateTimeOffset DueAt, Guid MemberId)
{
    /// <summary>
    /// Gets the conversation of the same contact for a next one made while finishing; empty keeps that of the finished one.
    /// </summary>
    public Guid ConversationId { get; init; }
}
