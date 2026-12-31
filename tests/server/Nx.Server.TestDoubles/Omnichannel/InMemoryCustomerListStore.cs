// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// Records what the list of customers in care is asked and answers with what a test set. Who is in the list is decided by
/// the PostgreSQL statements and tested there.
/// </summary>
public sealed class InMemoryCustomerListStore : ICustomerListStore
{
    /// <summary>Gets the page reads, in order.</summary>
    public List<(OrganizationId Organization, CustomerScope Scope, CustomerListFilter Filter, Guid Stage, CustomerCursor? After, int Limit)> Lists { get; } = [];

    /// <summary>Gets the total reads, in order.</summary>
    public List<(OrganizationId Organization, CustomerScope Scope)> Counts { get; } = [];

    /// <summary>Gets the pipeline each page and total read named, in order.</summary>
    public List<Guid> Pipelines { get; } = [];

    /// <summary>Gets the reads of closed deals, in order.</summary>
    public List<(OrganizationId Organization, CustomerScope Scope, DealOutcome Outcome, Guid Pipeline, DateTimeOffset Since, ClosedDealCursor? After, int Limit)> ClosedLists { get; } = [];

    /// <summary>Gets or sets the page to answer with.</summary>
    public CustomerPage Page { get; set; } = new([], false);

    /// <summary>Gets or sets the totals to answer with.</summary>
    public CustomerTotals Totals { get; set; } = new(0, 0, 0, 0, []);

    /// <inheritdoc />
    public Task<CustomerPage> ListAsync(
        OrganizationId organizationId,
        CustomerScope scope,
        CustomerListFilter filter,
        Guid stageId,
        Guid pipelineId,
        CustomerCursor? after,
        int limit,
        CancellationToken ct = default)
    {
        this.Lists.Add((organizationId, scope, filter, stageId, after, limit));
        this.Pipelines.Add(pipelineId);
        return Task.FromResult(this.Page);
    }

    /// <inheritdoc />
    public Task<CustomerTotals> CountAsync(OrganizationId organizationId, CustomerScope scope, Guid pipelineId, CancellationToken ct = default)
    {
        this.Pipelines.Add(pipelineId);
        this.Counts.Add((organizationId, scope));
        return Task.FromResult(this.Totals);
    }

    /// <inheritdoc />
    public Task<CustomerPage> ListClosedAsync(
        OrganizationId organizationId,
        CustomerScope scope,
        DealOutcome outcome,
        Guid pipelineId,
        DateTimeOffset since,
        ClosedDealCursor? after,
        int limit,
        CancellationToken ct = default)
    {
        this.ClosedLists.Add((organizationId, scope, outcome, pipelineId, since, after, limit));
        return Task.FromResult(this.Page);
    }
}
