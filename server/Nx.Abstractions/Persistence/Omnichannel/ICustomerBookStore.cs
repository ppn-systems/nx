// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// The book of all customers: every contact that is a person, neither merged away nor erased, that the reader may see; and
/// the writes a member makes about one. Scoped by <see cref="OrganizationId"/> (fail-closed).
/// </summary>
public interface ICustomerBookStore
{
    /// <summary>
    /// Reads at most <paramref name="limit"/> customers after <paramref name="after"/>, or after the first
    /// <paramref name="offset"/> rows of a numbered page, in the order of the query.
    /// </summary>
    Task<CustomerBookPage> ListAsync(
        OrganizationId organizationId,
        CustomerBookScope scope,
        CustomerBookQuery query,
        CustomerBookCursor? after,
        int limit,
        int offset = 0,
        CancellationToken ct = default);

    /// <summary>Counts the customers that match, up to <paramref name="cap"/>.</summary>
    Task<CustomerBookCount> CountAsync(
        OrganizationId organizationId,
        CustomerBookScope scope,
        CustomerBookQuery query,
        int cap,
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

    /// <summary>
    /// Adds the customers of an imported file in one transaction, each by the rules of <see cref="CreateAsync"/>. A customer
    /// whose id the same member already added is not written again and answers <c>Added</c>, so a line sent twice is one
    /// customer; an id another contact has answers <c>Invalid</c>. When any is written, <paramref name="audit"/> gives the
    /// entry for that number, written in the same transaction.
    /// </summary>
    /// <returns>One outcome per customer, in the order given.</returns>
    Task<IReadOnlyList<CustomerImportOutcome>> ImportAsync(
        OrganizationId organizationId,
        IReadOnlyList<NewCustomer> customers,
        Func<int, AuditLogEntry> audit,
        CancellationToken ct = default);

    /// <summary>The full phone numbers of those of <paramref name="contactIds"/> that have one, for an export.</summary>
    Task<IReadOnlyDictionary<Guid, string>> ReadPhonesAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> contactIds,
        CancellationToken ct = default);
}
