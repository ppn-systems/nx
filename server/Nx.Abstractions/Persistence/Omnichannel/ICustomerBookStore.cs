// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// The book of all customers: every contact that is a person, neither merged away nor erased, that the reader may see; and
/// the writes a member makes about one. Scoped by <see cref="OrganizationId"/> (fail-closed).
/// </summary>
public interface ICustomerBookStore
{
    /// <summary>Reads at most <paramref name="limit"/> customers after <paramref name="after"/>, in the order of the query.</summary>
    Task<CustomerBookPage> ListAsync(
        OrganizationId organizationId,
        CustomerBookScope scope,
        CustomerBookQuery query,
        CustomerBookCursor? after,
        int limit,
        CancellationToken ct = default);

    /// <summary>Counts the customers that match, up to <see cref="CustomerBookRules.CountCap"/>.</summary>
    Task<CustomerBookCount> CountAsync(
        OrganizationId organizationId,
        CustomerBookScope scope,
        CustomerBookQuery query,
        CancellationToken ct = default);

    /// <summary>Reads the details of a contact that is not erased; <see langword="null"/> when there is none.</summary>
    Task<CustomerDetailsRead?> GetDetailsAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default);

    /// <summary>Replaces the details, when the contact still has the version <paramref name="details"/> names.</summary>
    Task<CustomerDetailsWriteResult> SetDetailsAsync(
        OrganizationId organizationId,
        Guid contactId,
        CustomerDetails details,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Adds a customer, unless the phone number is another customer's: then nothing is written and the ids of those who have
    /// it are returned, oldest first. Two calls for one number cannot both add.
    /// </summary>
    /// <returns>Empty when the customer was added.</returns>
    Task<IReadOnlyList<Guid>> CreateAsync(OrganizationId organizationId, NewCustomer customer, CancellationToken ct = default);
}
