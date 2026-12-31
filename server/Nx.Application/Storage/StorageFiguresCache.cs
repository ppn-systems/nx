// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Application.Storage;

/// <summary>The sums of an organization and when they were read.</summary>
internal sealed record FiguresSnapshot<TSums>(TSums Sums, DateTimeOffset ReadAt);

/// <summary>
/// Runs at most one figures query per organization at a time, and holds its answer for <see cref="StorageQuota.Lifetime"/>.
/// The query sums every file it is about of the organization on a node other organizations share, so its cost must not grow with
/// the number of requests.
/// </summary>
internal sealed class StorageFiguresCache<TSums>
{
    // The query is shared, so it has its own time limit instead of any caller's.
    private static readonly TimeSpan s_queryTimeout = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<OrganizationId, Entry> _entries = new();
    private readonly TimeProvider _time;

    public StorageFiguresCache(TimeProvider time) => _time = time;

    /// <summary>
    /// Returns the held sums, or joins the running query, or starts one. <paramref name="ct"/> stops this caller's wait only.
    /// A query that fails is not held.
    /// </summary>
    public async Task<FiguresSnapshot<TSums>> GetAsync(
        OrganizationId organizationId,
        Func<CancellationToken, Task<TSums>> load,
        CancellationToken ct)
    {
        Entry entry = _entries.GetOrAdd(organizationId, static _ => new Entry());
        Task<FiguresSnapshot<TSums>> running;
        lock (entry.Sync)
        {
            if (entry.Held is { } held && _time.GetUtcNow() - held.ReadAt < StorageQuota.Lifetime)
            {
                return held;
            }

            running = entry.Running ??= this.LoadAsync(entry, entry.Version, load);
        }

        return await running.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Drops the held sums, and keeps a query that is running now from being held.</summary>
    public void Forget(OrganizationId organizationId)
    {
        if (_entries.TryGetValue(organizationId, out Entry? entry))
        {
            lock (entry.Sync)
            {
                entry.Version++;
                entry.Held = null;
            }
        }
    }

    private async Task<FiguresSnapshot<TSums>> LoadAsync(Entry entry, long version, Func<CancellationToken, Task<TSums>> load)
    {
        // Leaves the caller's lock before anything runs, so that Running is set before it can be cleared.
        await Task.Yield();
        try
        {
            using CancellationTokenSource timeout = new(s_queryTimeout);
            DateTimeOffset startedAt = _time.GetUtcNow();
            FiguresSnapshot<TSums> snapshot = new(await load(timeout.Token).ConfigureAwait(false), startedAt);
            lock (entry.Sync)
            {
                if (entry.Version == version)
                {
                    entry.Held = snapshot;
                }
            }

            return snapshot;
        }
        finally
        {
            lock (entry.Sync)
            {
                entry.Running = null;
            }
        }
    }

    private sealed class Entry
    {
        public Lock Sync { get; } = new();

        public long Version { get; set; }

        public FiguresSnapshot<TSums>? Held { get; set; }

        public Task<FiguresSnapshot<TSums>>? Running { get; set; }
    }
}
