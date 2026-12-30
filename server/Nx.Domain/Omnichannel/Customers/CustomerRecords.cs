// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.FollowUps;

namespace Nx.Domain.Omnichannel.Customers;

/// <summary>Whose customers are read: always only those the member may see.</summary>
/// <param name="MemberId">The reading member.</param>
/// <param name="SeesEveryContact">Whether they may see every contact (they may assign conversations).</param>
/// <param name="Mine">Only their own: the follow-up is for them, or a conversation of the contact is assigned to them.</param>
/// <param name="Now">The server's clock.</param>
/// <param name="EndOfDay">The end of the member's day.</param>
public sealed record CustomerScope(Guid MemberId, bool SeesEveryContact, bool Mine, DateTimeOffset Now, DateTimeOffset EndOfDay);

/// <summary>Where a page ended; times are whole milliseconds.</summary>
/// <param name="HasFollowUp">Whether that customer had a follow-up.</param>
/// <param name="At">The follow-up's due time, or without one the time the deal last changed.</param>
/// <param name="ContactId">The contact.</param>
public sealed record CustomerCursor(bool HasFollowUp, DateTimeOffset At, Guid ContactId);

/// <summary>Where a page of closed deals ended; the time is a whole millisecond.</summary>
/// <param name="ClosedAt">When that deal was closed.</param>
/// <param name="DealId">The deal.</param>
public sealed record ClosedDealCursor(DateTimeOffset ClosedAt, Guid DealId);

/// <summary>One customer in care.</summary>
public sealed record CustomerRecord
{
    /// <summary>Gets the contact id.</summary>
    public required Guid ContactId { get; init; }

    /// <summary>Gets the name as the inbox shows it. Personal data: never logged.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Gets the conversation to open; empty when the member sees none.</summary>
    public Guid ConversationId { get; init; }

    /// <summary>Gets the channel of that conversation; 0 without one.</summary>
    public ChannelKind ChannelKind { get; init; }

    /// <summary>Gets the members assigned to that conversation.</summary>
    public IReadOnlyList<Guid> AssigneeMemberIds { get; init; } = [];

    /// <summary>Gets when its last message was sent.</summary>
    public DateTimeOffset? LastMessageAt { get; init; }

    /// <summary>Gets the open deal.</summary>
    public DealRecord? Deal { get; init; }

    /// <summary>Gets the open follow-up.</summary>
    public FollowUpRecord? FollowUp { get; init; }
}

/// <summary>A page of customers.</summary>
/// <param name="Customers">The rows, in order.</param>
/// <param name="HasMore">Whether more follow.</param>
public sealed record CustomerPage(IReadOnlyList<CustomerRecord> Customers, bool HasMore);

/// <summary>The open deals on one step.</summary>
/// <param name="StageId">The step.</param>
/// <param name="OpenDeals">How many.</param>
/// <param name="Amount">Sum of their amounts.</param>
public sealed record CustomerStageTotal(Guid StageId, int OpenDeals, long Amount);

/// <summary>How many customers each filter holds, and what each step holds.</summary>
/// <param name="All">Customers in care.</param>
/// <param name="Overdue">With an overdue follow-up.</param>
/// <param name="Today">With a follow-up due in the rest of the day.</param>
/// <param name="WithoutFollowUp">With an open deal and no follow-up.</param>
/// <param name="Stages">One per step that holds an open deal.</param>
public sealed record CustomerTotals(int All, int Overdue, int Today, int WithoutFollowUp, IReadOnlyList<CustomerStageTotal> Stages)
{
    /// <summary>Gets those with a follow-up and no open deal, whichever pipeline was asked for.</summary>
    public int WithoutDeal { get; init; }

    /// <summary>Gets the deals won lately.</summary>
    public int Won { get; init; }

    /// <summary>Gets the deals lost lately.</summary>
    public int Lost { get; init; }
}
