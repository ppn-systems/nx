// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The writes of deals and tasks that are under way: one at a time for a customer, wherever on screen it was asked. The
/// customer is marked while the call runs, and the mark is gone before the caller sees the answer.
/// </summary>
internal sealed class CustomerWrites
{
    private readonly HashSet<Guid> _busy = [];

    /// <summary>The word for a write the server did not take.</summary>
    public static string RefusalKey(OpStatus status) => status switch
    {
        OpStatus.Stale or OpStatus.Conflict => nameof(LocalizationService.CareStale),
        OpStatus.Forbidden => nameof(LocalizationService.CareForbidden),
        OpStatus.Ok or OpStatus.Unauthorized or OpStatus.NotFound or OpStatus.Invalid or OpStatus.RateLimited
            or OpStatus.Unavailable or OpStatus.Fault or _ => nameof(LocalizationService.CareWriteFailed),
    };

    /// <summary>True while a write for the customer is under way.</summary>
    public bool IsBusy(Guid contactId) => _busy.Contains(contactId);

    /// <summary>
    /// Writes a deal of the customer; null, and nothing is called, while another write for them is under way.
    /// <paramref name="taken"/> runs once the customer is marked, before the call. A call that fails answers
    /// <see cref="OpStatus.Unavailable"/>.
    /// </summary>
    public Task<CustomerDealWriteOutcome?> TryDealAsync(Guid contactId, Func<Task<CustomerDealWriteOutcome>> write, Action? taken = null)
        => this.TryAsync(contactId, write, new CustomerDealWriteOutcome(OpStatus.Unavailable, null), taken);

    /// <summary>As <see cref="TryDealAsync"/>, for a task of the customer.</summary>
    public Task<CustomerTaskWriteOutcome?> TryTaskAsync(Guid contactId, Func<Task<CustomerTaskWriteOutcome>> write, Action? taken = null)
        => this.TryAsync(contactId, write, new CustomerTaskWriteOutcome(OpStatus.Unavailable, null), taken);

    private async Task<T?> TryAsync<T>(Guid contactId, Func<Task<T>> write, T failed, Action? taken)
        where T : class
    {
        if (!_busy.Add(contactId))
        {
            return null;
        }

        try
        {
            taken?.Invoke();
            return await SessionCallGuard.RunAsync(write, failed).ConfigureAwait(true);
        }
        finally
        {
            _ = _busy.Remove(contactId);
        }
    }
}
