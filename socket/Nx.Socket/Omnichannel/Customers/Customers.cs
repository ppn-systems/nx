// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;

namespace Nx.Socket.Omnichannel.Customers;

/// <summary>Which customers a list asks for.</summary>
/// <param name="EndOfDayAtUnixMs">The end of the caller's day, within the next 26 hours.</param>
/// <param name="Filter">Which of the customers in care.</param>
/// <param name="StageId">Only those on this step; empty = any.</param>
/// <param name="Mine">Only the caller's own.</param>
/// <param name="Limit">Most rows a page; 0 = the most the server gives.</param>
/// <param name="PipelineId">Only those whose deal stands in this pipeline; empty = any.</param>
public sealed record CustomerListQuery(
    long EndOfDayAtUnixMs,
    CustomerListFilter Filter = CustomerListFilter.All,
    Guid StageId = default,
    bool Mine = false,
    int Limit = 0,
    Guid PipelineId = default);

/// <summary>Which closed deals a page asks for.</summary>
/// <param name="Outcome">Won or lost.</param>
/// <param name="PipelineId">Only deals of this pipeline; empty = any.</param>
/// <param name="Mine">Only the caller's own customers.</param>
/// <param name="Limit">Most rows a page; 0 = the most the server gives.</param>
public sealed record ClosedDealQuery(
    DealOutcome Outcome,
    Guid PipelineId = default,
    bool Mine = false,
    int Limit = 0);

/// <summary>Where a page of closed deals ended.</summary>
/// <param name="DealId">Deal of the last row.</param>
/// <param name="ClosedAtUnixMs">When it was closed.</param>
public sealed record ClosedDealPageKey(Guid DealId, long ClosedAtUnixMs);

/// <summary>Client outcome of <c>ListClosedDeals</c>.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Customers">The page, newest first; the deal of a row is the closed one.</param>
/// <param name="Next">What to ask the next page after; <see langword="null"/> at the end.</param>
public sealed record ClosedDealListOutcome(OpStatus Status, IReadOnlyList<CustomerSnapshot> Customers, ClosedDealPageKey? Next)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Where a page ended, to ask for the next one.</summary>
/// <param name="ContactId">Contact of the last row.</param>
/// <param name="HasFollowUp">Whether it had a follow-up.</param>
/// <param name="AtUnixMs">Its due time, or the time its deal last changed.</param>
public sealed record CustomerPageKey(Guid ContactId, bool HasFollowUp, long AtUnixMs);

/// <summary>Immutable copy of one customer in care.</summary>
/// <param name="ContactId">Contact identifier.</param>
/// <param name="DisplayName">Name as the inbox shows it.</param>
/// <param name="ConversationId">Conversation to open; empty = none the caller sees.</param>
/// <param name="ChannelKind">Channel of that conversation; 0 without one.</param>
/// <param name="AssigneeMemberIds">Members assigned to that conversation.</param>
/// <param name="LastMessageAtUnixMs">When its last message was sent; 0 = never.</param>
/// <param name="Deal">The open deal.</param>
/// <param name="FollowUp">The open follow-up.</param>
public sealed record CustomerSnapshot(
    Guid ContactId,
    string DisplayName,
    Guid ConversationId,
    ChannelKind ChannelKind,
    IReadOnlyList<Guid> AssigneeMemberIds,
    long LastMessageAtUnixMs,
    DealSnapshot? Deal,
    FollowUpSnapshot? FollowUp);

/// <summary>Client outcome of <c>ListCustomers</c>.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Customers">The page, in order.</param>
/// <param name="Next">What to ask the next page after; <see langword="null"/> at the end.</param>
public sealed record CustomerListOutcome(OpStatus Status, IReadOnlyList<CustomerSnapshot> Customers, CustomerPageKey? Next)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>The open deals on one step.</summary>
/// <param name="StageId">Step identifier.</param>
/// <param name="OpenDeals">How many.</param>
/// <param name="Amount">Sum of their amounts in whole đồng.</param>
public sealed record CustomerStageTotalSnapshot(Guid StageId, int OpenDeals, long Amount);

/// <summary>Client outcome of <c>GetCustomerTotals</c>.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="All">Customers in care.</param>
/// <param name="Overdue">With an overdue follow-up.</param>
/// <param name="Today">With a follow-up due in the rest of the day.</param>
/// <param name="WithoutFollowUp">With an open deal and no follow-up.</param>
/// <param name="Stages">One entry per step that holds an open deal.</param>
/// <param name="WithoutDeal">With a follow-up and no open deal, whichever pipeline was asked for.</param>
/// <param name="Won">Deals won in the last 30 days.</param>
/// <param name="Lost">Deals lost in the last 30 days.</param>
public sealed record CustomerTotalsOutcome(
    OpStatus Status,
    int All,
    int Overdue,
    int Today,
    int WithoutFollowUp,
    IReadOnlyList<CustomerStageTotalSnapshot> Stages,
    int WithoutDeal,
    int Won,
    int Lost)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
