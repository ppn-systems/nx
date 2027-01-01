// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// Records what the book of customers is asked and answers with what a test set. Who is in the book and in which order is
/// decided by the PostgreSQL statements and tested there.
/// </summary>
public sealed class InMemoryCustomerBookStore : ICustomerBookStore
{
    /// <summary>The offsets asked for, one for each list.</summary>
    public List<int> Offsets { get; } = [];

    /// <summary>Gets the page reads, in order.</summary>
    public List<(OrganizationId Organization, CustomerBookScope Scope, CustomerBookQuery Query, CustomerBookCursor? After, int Limit)> Lists { get; } = [];

    /// <summary>Gets the counts, in order.</summary>
    public List<(OrganizationId Organization, CustomerBookScope Scope, CustomerBookQuery Query)> Counts { get; } = [];

    /// <summary>Gets the most each count was to count to, in order.</summary>
    public List<int> Caps { get; } = [];

    /// <summary>Gets the contacts whose details were read.</summary>
    public List<Guid> Reads { get; } = [];

    /// <summary>Gets the writes of details, in order.</summary>
    public List<(Guid Contact, CustomerDetails Details, DateTimeOffset At)> Writes { get; } = [];

    /// <summary>Gets the customers asked to be added.</summary>
    public List<NewCustomer> Added { get; } = [];

    /// <summary>Gets or sets what runs when a page is read.</summary>
    public Action? OnList { get; set; }

    /// <summary>Gets or sets the page to answer with.</summary>
    public CustomerBookPage Page { get; set; } = new([], false, 0);

    /// <summary>Gets or sets the count to answer with.</summary>
    public CustomerBookCount Count { get; set; } = new(0, false);

    /// <summary>Gets or sets the details to answer with.</summary>
    public CustomerDetailsRead? Details { get; set; }

    /// <summary>Gets or sets the outcome of a write.</summary>
    public CustomerDetailsWriteResult Written { get; set; } = new(CustomerDetailsWriteStatus.Ok, null);

    /// <summary>Gets or sets the holders of the number of a customer being added.</summary>
    public IReadOnlyList<Guid> Holders { get; set; } = [];

    /// <inheritdoc />
    public Task<CustomerBookPage> ListAsync(
        OrganizationId organizationId,
        CustomerBookScope scope,
        CustomerBookQuery query,
        CustomerBookCursor? after,
        int limit,
        int offset = 0,
        CancellationToken ct = default)
    {
        this.Offsets.Add(offset);
        this.Lists.Add((organizationId, scope, query, after, limit));
        this.OnList?.Invoke();
        return Task.FromResult(this.Page);
    }

    /// <inheritdoc />
    public Task<CustomerBookCount> CountAsync(
        OrganizationId organizationId,
        CustomerBookScope scope,
        CustomerBookQuery query,
        int cap,
        CancellationToken ct = default)
    {
        this.Caps.Add(cap);
        this.Counts.Add((organizationId, scope, query));
        return Task.FromResult(this.Count);
    }

    /// <inheritdoc />
    public Task<CustomerDetailsRead?> GetDetailsAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        this.Reads.Add(contactId);
        return Task.FromResult(this.Details);
    }

    /// <inheritdoc />
    public Task<CustomerDetailsWriteResult> SetDetailsAsync(
        OrganizationId organizationId,
        Guid contactId,
        CustomerDetails details,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        this.Writes.Add((contactId, details, now));
        return Task.FromResult(this.Written);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Guid>> CreateAsync(OrganizationId organizationId, NewCustomer customer, CancellationToken ct = default)
    {
        this.Added.Add(customer);
        return Task.FromResult(this.Holders);
    }

    /// <summary>Gets the customers of each import, in order.</summary>
    public List<IReadOnlyList<NewCustomer>> Imports { get; } = [];

    /// <summary>Gets the audit entries an import asked for, one per import that added.</summary>
    public List<AuditLogEntry> ImportAudits { get; } = [];

    /// <summary>Gets or sets the outcomes of an import; without them every customer is added.</summary>
    public IReadOnlyList<CustomerImportOutcome>? Imported { get; set; }

    /// <summary>Gets or sets the full numbers by contact.</summary>
    public Dictionary<Guid, string> Phones { get; } = [];

    /// <inheritdoc />
    public Task<IReadOnlyList<CustomerImportOutcome>> ImportAsync(
        OrganizationId organizationId,
        IReadOnlyList<NewCustomer> customers,
        Func<int, AuditLogEntry> audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(customers);
        this.Imports.Add(customers);
        IReadOnlyList<CustomerImportOutcome> outcomes = this.Imported ?? [.. customers.Select(static _ => CustomerImportOutcome.Added)];
        int added = outcomes.Count(static o => o == CustomerImportOutcome.Added);
        if (added > 0)
        {
            this.ImportAudits.Add(audit(added));
        }

        return Task.FromResult(outcomes);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, string>> ReadPhonesAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> contactIds,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<Guid, string>>(
            contactIds.Where(this.Phones.ContainsKey).ToDictionary(static id => id, id => this.Phones[id]));
}
