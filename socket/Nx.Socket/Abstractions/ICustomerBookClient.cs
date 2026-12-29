// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Abstractions;

/// <summary>The book of all customers.</summary>
public interface ICustomerBookClient
{
    /// <summary>
    /// Reads a page, from the start or after <paramref name="after"/>, the <c>Next</c> of the page before with the same query.
    /// The count comes with the first page only. A customer that moved between two reads may be missed or come twice.
    /// </summary>
    Task<CustomerBookOutcome> ListAsync(CustomerBookFilter query, CustomerBookPageKey? after, CancellationToken ct = default);

    /// <summary>Adds a customer by hand. With <c>Conflict</c> the number is in use; the outcome names its holder when the caller may see them.</summary>
    Task<CustomerCreateOutcome> CreateAsync(NewCustomerDraft customer, CancellationToken ct = default);

    /// <summary>Reads birthday, e-mail and gender of a contact.</summary>
    Task<CustomerDetailsOutcome> GetDetailsAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Replaces the details of a contact with those given, naming the version they were read at. <c>Stale</c> brings the
    /// details as they are now.
    /// </summary>
    Task<CustomerDetailsOutcome> SetDetailsAsync(Guid contactId, CustomerDetailsSnapshot details, CancellationToken ct = default);
}
