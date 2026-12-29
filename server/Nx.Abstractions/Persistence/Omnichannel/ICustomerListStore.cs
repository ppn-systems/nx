// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Reads the customers in care: the contacts, neither merged away nor erased, with an open deal or an open follow-up, that
/// the member of the scope may see. Scoped by <see cref="OrganizationId"/> (fail-closed).
/// </summary>
public interface ICustomerListStore
{
    /// <summary>
    /// Reads at most <paramref name="limit"/> customers after <paramref name="after"/>: those with a follow-up first, by due
    /// time, then those without one, by the time the deal last changed; the contact id breaks ties.
    /// </summary>
    Task<CustomerPage> ListAsync(
        OrganizationId organizationId,
        CustomerScope scope,
        CustomerListFilter filter,
        Guid stageId,
        CustomerCursor? after,
        int limit,
        CancellationToken ct = default);

    /// <summary>Counts the customers of each filter, and the open deals of each step among them.</summary>
    Task<CustomerTotals> CountAsync(OrganizationId organizationId, CustomerScope scope, CancellationToken ct = default);
}
