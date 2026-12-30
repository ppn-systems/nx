// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Abstractions.Omnichannel;

/// <summary>A page of customers as a client asks for it; checked by the service.</summary>
/// <param name="Filter">Which customers.</param>
/// <param name="StageId">Only those on this step; empty = any.</param>
/// <param name="Mine">Only the caller's own.</param>
/// <param name="EndOfDayAtUnixMs">The end of the caller's day.</param>
/// <param name="AfterContactId">Contact of the last row of the previous page; empty = the first page.</param>
/// <param name="AfterHasFollowUp">Whether that row had a follow-up.</param>
/// <param name="AfterAtUnixMs">That row's due time, or the time its deal last changed.</param>
/// <param name="Limit">Most rows wanted.</param>
public sealed record CustomerListRequest(
    CustomerListFilter Filter,
    Guid StageId,
    bool Mine,
    long EndOfDayAtUnixMs,
    Guid AfterContactId,
    bool AfterHasFollowUp,
    long AfterAtUnixMs,
    int Limit)
{
    /// <summary>Gets the pipeline the open deal must stand in; empty = any.</summary>
    public Guid PipelineId { get; init; }
}

/// <summary>A page of closed deals as a client asks for it; checked by the service.</summary>
/// <param name="Outcome">Won or lost.</param>
/// <param name="PipelineId">Only deals of this pipeline; empty = any.</param>
/// <param name="Mine">Only the caller's own.</param>
/// <param name="AfterDealId">Deal of the last row of the previous page; empty = the first page.</param>
/// <param name="AfterClosedAtUnixMs">When that deal was closed.</param>
/// <param name="Limit">Most rows wanted.</param>
public sealed record ClosedDealListRequest(
    DealOutcome Outcome,
    Guid PipelineId,
    bool Mine,
    Guid AfterDealId,
    long AfterClosedAtUnixMs,
    int Limit);

/// <summary>Outcome of a page read.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Page">The page; <see langword="null"/> for a refusal.</param>
public sealed record CustomerListResult(OpStatus Status, CustomerPage? Page);

/// <summary>Outcome of a totals read.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Totals">The totals; <see langword="null"/> for a refusal.</param>
public sealed record CustomerTotalsResult(OpStatus Status, CustomerTotals? Totals);

/// <summary>The customers in care: permission and limits around <c>ICustomerListStore</c>.</summary>
public interface ICustomerListService
{
    /// <summary>Reads a page of the customers the caller may see.</summary>
    Task<CustomerListResult> ListAsync(RequestContext context, CustomerListRequest request, CancellationToken ct = default);

    /// <summary>Reads the totals over the customers the caller may see.</summary>
    Task<CustomerTotalsResult> CountAsync(RequestContext context, bool mine, long endOfDayAtUnixMs, Guid pipelineId, CancellationToken ct = default);

    /// <summary>Reads a page of the deals closed lately, of customers the caller may see.</summary>
    Task<CustomerListResult> ListClosedAsync(RequestContext context, ClosedDealListRequest request, CancellationToken ct = default);
}
