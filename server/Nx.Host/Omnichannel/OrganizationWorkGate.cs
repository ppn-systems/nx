// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Per-organization serialisation with a bound on how many organizations run at once.
/// One run per organization at a time; background runs requested while one is already waiting are coalesced.
/// </summary>
internal sealed class OrganizationWorkGate : IDisposable
{
    private readonly ConcurrentDictionary<OrganizationId, SemaphoreSlim> _organizationGates = new();
    private readonly SemaphoreSlim _slots;
    private readonly ConcurrentDictionary<OrganizationId, byte> _queued = new();
    private readonly ConcurrentDictionary<Task, byte> _running = new();

    public OrganizationWorkGate(int maxParallelOrganizations)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxParallelOrganizations, 1);
        _slots = new SemaphoreSlim(maxParallelOrganizations, maxParallelOrganizations);
    }

    /// <summary>Runs <paramref name="work"/> exclusively for the organization and within the global bound.</summary>
    public async Task<T> RunAsync<T>(OrganizationId organizationId, Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(work);

        // Organization first, slot second: a slot is never held while waiting for an organization gate.
        SemaphoreSlim organizationGate = _organizationGates.GetOrAdd(organizationId, static _ => new SemaphoreSlim(1, 1));
        await organizationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _slots.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await work(ct).ConfigureAwait(false);
            }
            finally
            {
                _ = _slots.Release();
            }
        }
        finally
        {
            _ = organizationGate.Release();
        }
    }

    /// <summary>Starts a background run unless one for the organization is already waiting to start.</summary>
    public void Schedule(OrganizationId organizationId, Func<OrganizationId, CancellationToken, Task> work, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (!_queued.TryAdd(organizationId, 0))
        {
            return;
        }

        Task task = Task.Run(
            async () =>
            {
                try
                {
                    _ = await this.RunAsync(
                        organizationId,
                        async token =>
                        {
                            _ = _queued.TryRemove(organizationId, out _);
                            await work(organizationId, token).ConfigureAwait(false);
                            return 0;
                        },
                        ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    // Shutdown requested.
                }
                finally
                {
                    _ = _queued.TryRemove(organizationId, out _);
                }
            },
            CancellationToken.None);
        _ = _running.TryAdd(task, 0);
        _ = task.ContinueWith(t => _running.TryRemove(t, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Completes when every scheduled background run has finished.</summary>
    public Task WhenIdleAsync() => Task.WhenAll([.. _running.Keys]);

    public void Dispose()
    {
        foreach (SemaphoreSlim gate in _organizationGates.Values)
        {
            gate.Dispose();
        }

        _slots.Dispose();
    }
}
