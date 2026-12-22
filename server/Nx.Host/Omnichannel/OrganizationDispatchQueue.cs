// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Runs work of one organization in the order it was queued and work of different organizations in parallel, with a
/// bound on how many run at once. Unlike <see cref="OrganizationWorkGate"/> it keeps the order and never coalesces.
/// </summary>
internal sealed class OrganizationDispatchQueue : IDisposable
{
    private readonly System.Threading.Lock _lock = new();
    private readonly Dictionary<OrganizationId, Task> _tails = [];
    private readonly SemaphoreSlim _slots;

    public OrganizationDispatchQueue(int maxParallelOrganizations)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxParallelOrganizations, 1);
        _slots = new SemaphoreSlim(maxParallelOrganizations, maxParallelOrganizations);
    }

    /// <summary>Queues <paramref name="work"/> behind the earlier work of the organization and returns at once.</summary>
    public void Enqueue(OrganizationId organizationId, Func<CancellationToken, Task> work, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (_lock)
        {
            Task previous = _tails.GetValueOrDefault(organizationId, Task.CompletedTask);
            _tails[organizationId] = this.RunAfterAsync(previous, work, ct);
        }
    }

    /// <summary>Completes when everything queued so far has finished or was cancelled.</summary>
    public async Task WhenIdleAsync()
    {
        Task[] tails;
        lock (_lock)
        {
            tails = [.. _tails.Values];
        }

        await Task.WhenAll(tails).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Releases the slots; call only after <see cref="WhenIdleAsync"/>.</summary>
    public void Dispose() => _slots.Dispose();

    private async Task RunAfterAsync(Task previous, Func<CancellationToken, Task> work, CancellationToken ct)
    {
        // Yield so that Enqueue returns before any work starts; a failed predecessor does not stop its successors.
        await Task.Yield();
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await _slots.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await work(ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _slots.Release();
        }
    }
}
