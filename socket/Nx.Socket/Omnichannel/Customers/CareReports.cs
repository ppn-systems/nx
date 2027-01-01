// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel.Customers;

/// <summary>Counts and waits of a period or of one day; waits are in milliseconds.</summary>
public sealed record CareFiguresSnapshot(
    int NewConversations,
    int CustomerMessages,
    int Replies,
    int AnsweredWaits,
    long MedianWaitMs,
    long P90WaitMs,
    int Within5Minutes,
    int Within15Minutes,
    int Within60Minutes);

/// <summary>The figures of one day.</summary>
public sealed record CareDaySnapshot(long DayStartAtUnixMs, CareFiguresSnapshot Figures);

/// <summary>The figures of one member.</summary>
public sealed record CareMemberSnapshot(
    Guid MemberId,
    string DisplayName,
    bool IsErased,
    int Replies,
    int AnsweredWaits,
    long MedianWaitMs,
    int AssignedNow);

/// <summary>The customer-care figures of one period.</summary>
public sealed record CareReportSnapshot(
    int OpenNow,
    int UnassignedNow,
    int WaitingNow,
    long LongestWaitSinceAtUnixMs,
    CareFiguresSnapshot Totals,
    IReadOnlyList<CareDaySnapshot> Days,
    IReadOnlyList<CareMemberSnapshot> Members,
    bool MembersTruncated);

/// <summary>Reply of a report request; the report is present when the status is <see cref="OpStatus.Ok"/>.</summary>
public sealed record CareReportOutcome(OpStatus Status, CareReportSnapshot? Report);
