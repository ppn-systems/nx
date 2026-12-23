// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Reports;

/// <summary>Counts and waits of a period or of one day.</summary>
/// <param name="NewConversations">Conversations that began.</param>
/// <param name="CustomerMessages">Messages received from customers.</param>
/// <param name="Replies">Replies sent, from Nx or from the phone.</param>
/// <param name="AnsweredWaits">Waits that ended with a reply.</param>
/// <param name="MedianWaitMs">Median wait in milliseconds; 0 when there is none.</param>
/// <param name="P90WaitMs">90th percentile of the waits in milliseconds; 0 when there is none.</param>
/// <param name="Within5Minutes">Waits answered within 5 minutes.</param>
/// <param name="Within15Minutes">Waits answered within 15 minutes.</param>
/// <param name="Within60Minutes">Waits answered within 60 minutes.</param>
public sealed record CareFigures(
    int NewConversations,
    int CustomerMessages,
    int Replies,
    int AnsweredWaits,
    long MedianWaitMs,
    long P90WaitMs,
    int Within5Minutes,
    int Within15Minutes,
    int Within60Minutes)
{
    /// <summary>A period in which nothing happened.</summary>
    public static CareFigures Empty { get; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0);
}

/// <summary>The figures of one day.</summary>
/// <param name="StartUtc">Local midnight of the day, as a UTC instant.</param>
/// <param name="Figures">The figures of the day.</param>
public sealed record CareDay(DateTimeOffset StartUtc, CareFigures Figures);

/// <summary>The figures of one member.</summary>
/// <param name="MemberId">Member.</param>
/// <param name="DisplayName">Display name; empty for an erased member.</param>
/// <param name="IsErased">Whether the member's personal data was erased.</param>
/// <param name="Replies">Replies sent in the period.</param>
/// <param name="AnsweredWaits">Waits this member ended in the period.</param>
/// <param name="MedianWaitMs">Median of those waits in milliseconds; 0 when there is none.</param>
/// <param name="AssignedNow">Open conversations assigned to the member now.</param>
public sealed record CareMember(Guid MemberId, string DisplayName, bool IsErased, int Replies, int AnsweredWaits, long MedianWaitMs, int AssignedNow);

/// <summary>What is waiting at this moment.</summary>
/// <param name="Open">Open conversations.</param>
/// <param name="Unassigned">Open conversations with no assignee.</param>
/// <param name="Waiting">Conversations whose customer waits for a reply.</param>
/// <param name="LongestWaitSinceUtc">When the longest present wait began, or <see langword="null"/>.</param>
public sealed record CareNow(int Open, int Unassigned, int Waiting, DateTimeOffset? LongestWaitSinceUtc);

/// <summary>The customer-care figures of one period. Single customers only; group conversations are not counted.</summary>
/// <param name="Now">The present state.</param>
/// <param name="Totals">Figures of the whole period.</param>
/// <param name="Days">Figures of every day, oldest first.</param>
/// <param name="Members">Per-member figures, busiest first.</param>
/// <param name="MembersTruncated">Whether members were left out.</param>
public sealed record CareReport(
    CareNow Now,
    CareFigures Totals,
    IReadOnlyList<CareDay> Days,
    IReadOnlyList<CareMember> Members,
    bool MembersTruncated);
