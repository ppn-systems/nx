// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>The book of all customers. Nothing of it is stored on the device.</summary>
public interface ICustomerBook
{
    /// <summary>Reads a page, from the start or after <paramref name="after"/>.</summary>
    Task<CustomerBookPage> LoadPageAsync(CustomerBookRequest request, CustomerBookKey? after, CancellationToken ct = default);

    /// <summary>Adds a customer by hand.</summary>
    Task<CustomerAdded> AddAsync(NewCustomer customer, CancellationToken ct = default);

    /// <summary>Reads birthday, e-mail and gender.</summary>
    Task<CustomerDetailsAnswer> LoadDetailsAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>Replaces them, naming the version they were read at.</summary>
    Task<CustomerDetailsAnswer> SaveDetailsAsync(Guid contactId, CustomerDetails details, CancellationToken ct = default);

    /// <summary>Reads the name and the full phone of one customer.</summary>
    Task<CustomerContact> LoadContactAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>The channel accounts the server listed.</summary>
    IReadOnlyList<CustomerChannelAccount> ChannelAccounts { get; }

    /// <summary>Raised with the name and the full phone of a contact that changed.</summary>
    IDisposable SubscribeContactChanged(Action<Guid, string, string> onChanged);
}
