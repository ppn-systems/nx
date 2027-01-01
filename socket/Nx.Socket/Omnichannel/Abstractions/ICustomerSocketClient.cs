// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Omnichannel.Customers;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>The customers in care: those with an open deal, an open follow-up, or both.</summary>
public interface ICustomerSocketClient
{
    /// <summary>
    /// Reads a page, from the start or after <paramref name="after"/>, the <c>Next</c> of the page before. A customer that
    /// moved between two reads may be missed or come twice; the caller removes duplicates by contact.
    /// </summary>
    Task<CustomerListOutcome> ListCustomersAsync(CustomerListQuery query, CustomerPageKey? after, CancellationToken ct = default);

    /// <summary>Reads the totals of the filters and steps, for the caller's own customers when <paramref name="mine"/> is set.</summary>
    Task<CustomerTotalsOutcome> GetCustomerTotalsAsync(bool mine, long endOfDayAtUnixMs, Guid pipelineId = default, CancellationToken ct = default);

    /// <summary>Reads a page of the deals won or lost in the last 30 days, newest first.</summary>
    Task<ClosedDealListOutcome> ListClosedDealsAsync(ClosedDealQuery query, ClosedDealPageKey? after, CancellationToken ct = default);
}
