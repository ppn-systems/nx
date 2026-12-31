// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;

namespace Nx.UI.Core.Omnichannel;

/// <summary>Which customers in care to read.</summary>
/// <param name="EndOfDayUtc">The end of the device's local day.</param>
/// <param name="Filter">Which of them.</param>
/// <param name="StageId">Only those on this step; empty = any.</param>
/// <param name="Mine">Only the signed-in member's own.</param>
/// <param name="PipelineId">Only those whose open deal stands in this pipeline; empty = any.</param>
public sealed record CustomerListRequest(DateTimeOffset EndOfDayUtc, CustomerListFilter Filter, Guid StageId, bool Mine, Guid PipelineId = default);

/// <summary>Which closed deals to read.</summary>
/// <param name="Outcome">Won or lost.</param>
/// <param name="PipelineId">Only deals of this pipeline; empty = any.</param>
/// <param name="Mine">Only the signed-in member's own customers.</param>
public sealed record CustomerClosedRequest(DealOutcome Outcome, Guid PipelineId, bool Mine);

/// <summary>Where a page of closed deals ended.</summary>
/// <param name="DealId">Deal of the last row.</param>
/// <param name="ClosedAtUnixMs">When it was closed.</param>
public sealed record CustomerClosedKey(Guid DealId, long ClosedAtUnixMs);

/// <summary>One page of closed deals, newest first.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Customers">The page; the deal of each is the closed one.</param>
/// <param name="Next">What to ask the next page after; <see langword="null"/> at the end.</param>
public sealed record CustomerClosedPage(OpStatus Status, IReadOnlyList<CustomerListEntry> Customers, CustomerClosedKey? Next);

/// <summary>The place of a customer in the order of the list.</summary>
/// <param name="ContactId">Customer.</param>
/// <param name="HasTask">Those with a task come first.</param>
/// <param name="AtUnixMs">The task's due time, or without a task the time the deal last changed.</param>
public sealed record CustomerListKey(Guid ContactId, bool HasTask, long AtUnixMs);

/// <summary>One customer in care as the server listed it.</summary>
/// <param name="Name">Name as the inbox shows it.</param>
/// <param name="ConversationId">Conversation to open; empty = none the member sees.</param>
/// <param name="Channel">Channel of that conversation.</param>
/// <param name="AssigneeIds">Members assigned to that conversation.</param>
/// <param name="Deal">The open deal.</param>
/// <param name="Task">The open task.</param>
/// <param name="Key">Place in the order.</param>
public sealed record CustomerListEntry(
    string Name,
    Guid ConversationId,
    ChannelKind Channel,
    IReadOnlyList<Guid> AssigneeIds,
    CustomerDeal? Deal,
    CustomerTask? Task,
    CustomerListKey Key);

/// <summary>One page of the list.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Customers">The page, in order.</param>
/// <param name="Next">What to ask the next page after; <see langword="null"/> at the end.</param>
public sealed record CustomerListPage(OpStatus Status, IReadOnlyList<CustomerListEntry> Customers, CustomerListKey? Next);

/// <summary>The open deals on one step.</summary>
/// <param name="StageId">Step.</param>
/// <param name="OpenDeals">How many.</param>
/// <param name="Amount">Sum of their amounts in whole đồng.</param>
public sealed record CustomerStageTotal(Guid StageId, int OpenDeals, long Amount);

/// <summary>How many customers each filter holds.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="All">Customers in care.</param>
/// <param name="Overdue">With an overdue task.</param>
/// <param name="Today">With a task due in the rest of the day.</param>
/// <param name="WithoutTask">With an open deal and no task.</param>
/// <param name="Stages">One entry per step that holds an open deal.</param>
/// <param name="Won">Deals won in the last 30 days.</param>
/// <param name="Lost">Deals lost in the last 30 days.</param>
public sealed record CustomerTotals(
    OpStatus Status,
    int All,
    int Overdue,
    int Today,
    int WithoutTask,
    IReadOnlyList<CustomerStageTotal> Stages,
    int Won = 0,
    int Lost = 0);
