// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Runs the notifications of one organization one at a time in the order they were queued, and those of different
/// organizations in parallel, with a bound on what runs and on what waits:
/// <list type="bullet">
/// <item>a notification equal to one that still waits joins it (one equal to a running one is queued again);</item>
/// <item>at most a fixed number, set for each channel, wait per organization and channel; further ones are dropped and reported once per
/// episode, when that backlog has emptied;</item>
/// <item>an organization whose work is slow moves to a second set of slots, so that it does not keep the first;</item>
/// <item>nothing is held for an organization without work.</item>
/// </list>
/// </summary>
internal sealed class OrganizationDispatchQueue : IDisposable
{
    private readonly System.Threading.Lock _lock = new();
    private readonly Dictionary<OrganizationId, Backlog> _organizations = [];
    private readonly SemaphoreSlim _slots;
    private readonly SemaphoreSlim _slowSlots;
    private readonly Func<string, int> _maxWaiting;
    private readonly TimeSpan _slowAfter;
    private readonly TimeProvider _time;
    private readonly Action<OrganizationId, string, int> _onDropped;

    public OrganizationDispatchQueue(
        int maxParallelOrganizations,
        Func<string, int> maxWaiting,
        TimeSpan slowAfter,
        TimeProvider timeProvider,
        Action<OrganizationId, string, int> onDropped)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxParallelOrganizations, 1);
        ArgumentNullException.ThrowIfNull(maxWaiting);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(slowAfter, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(onDropped);

        _slots = new SemaphoreSlim(maxParallelOrganizations, maxParallelOrganizations);
        _slowSlots = new SemaphoreSlim(maxParallelOrganizations, maxParallelOrganizations);
        _maxWaiting = maxWaiting;
        _slowAfter = slowAfter;
        _time = timeProvider;
        _onDropped = onDropped;
    }

    /// <summary>How many organizations have work queued or running.</summary>
    public int ActiveOrganizations
    {
        get
        {
            lock (_lock)
            {
                return _organizations.Count;
            }
        }
    }

    /// <summary>Queues <paramref name="work"/> behind the earlier work of the organization and returns at once.</summary>
    public void Enqueue(
        OrganizationId organizationId,
        string channel,
        string payload,
        Func<CancellationToken, Task> work,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(work);
        lock (_lock)
        {
            bool idle = !_organizations.TryGetValue(organizationId, out Backlog? backlog);
            backlog ??= new Backlog();
            if (backlog.Keys.Contains((channel, payload)))
            {
                return;
            }

            if (!backlog.Channels.TryGetValue(channel, out ChannelBacklog? waiting))
            {
                waiting = new ChannelBacklog(_maxWaiting(channel));
                backlog.Channels.Add(channel, waiting);
            }

            if (waiting.Count >= waiting.Limit)
            {
                waiting.Dropped++;
                return;
            }

            waiting.Count++;
            _ = backlog.Keys.Add((channel, payload));
            backlog.Waiting.Enqueue((channel, payload, work));
            if (idle)
            {
                // The pump yields first, so it cannot run (or remove the entry) before this lock is released.
                _organizations.Add(organizationId, backlog);
                backlog.Pump = this.PumpAsync(organizationId, backlog, ct);
            }
        }
    }

    /// <summary>Completes when everything queued so far has finished or was cancelled.</summary>
    public async Task WhenIdleAsync()
    {
        List<Task> pumps = [];
        lock (_lock)
        {
            foreach (Backlog backlog in _organizations.Values)
            {
                pumps.Add(backlog.Pump);
            }
        }

        await Task.WhenAll(pumps).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Releases the slots; call only after <see cref="WhenIdleAsync"/>.</summary>
    public void Dispose()
    {
        _slots.Dispose();
        _slowSlots.Dispose();
    }

    private static async Task InvokeAsync(Func<CancellationToken, Task> work, CancellationToken ct)
        => await work(ct).ConfigureAwait(false);

    private async Task PumpAsync(OrganizationId organizationId, Backlog backlog, CancellationToken ct)
    {
        await Task.Yield();
        while (true)
        {
            SemaphoreSlim slot = backlog.Slow ? _slowSlots : _slots;
            Task taken = slot.WaitAsync(ct);
            await taken.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (ct.IsCancellationRequested)
            {
                // Waiting work is dropped on shutdown.
                if (taken.IsCompletedSuccessfully)
                {
                    _ = slot.Release();
                }

                this.Abandon(organizationId, backlog);
                return;
            }

            // The work is taken only now: while it waits for a slot, equal notifications still join it.
            Func<CancellationToken, Task> work;
            string channel;
            int dropped = 0;
            lock (_lock)
            {
                (channel, string payload, work) = backlog.Waiting.Dequeue();
                _ = backlog.Keys.Remove((channel, payload));
                ChannelBacklog waiting = backlog.Channels[channel];
                if (--waiting.Count == 0)
                {
                    dropped = waiting.Dropped;
                    _ = backlog.Channels.Remove(channel);
                }
            }

            if (dropped > 0)
            {
                _onDropped(organizationId, channel, dropped);
            }

            await this.RunInSlotAsync(backlog, slot, work, ct).ConfigureAwait(false);

            lock (_lock)
            {
                if (backlog.Waiting.Count == 0)
                {
                    _ = _organizations.Remove(organizationId);
                    return;
                }
            }
        }
    }

    // Releases the slot it is given, or the slow one it trades it for. A failed run does not stop the later ones.
    private async Task RunInSlotAsync(Backlog backlog, SemaphoreSlim slot, Func<CancellationToken, Task> work, CancellationToken ct)
    {
        long started = _time.GetTimestamp();
        using CancellationTokenSource finished = new();

        // The timer exists before the work starts, so that a test clock can be advanced as soon as the work runs.
        Task? slow = backlog.Slow ? null : Task.Delay(_slowAfter, _time, finished.Token);
        Task run = InvokeAsync(work, ct);
        if (slow is not null && await Task.WhenAny(run, slow).ConfigureAwait(false) == slow && !run.IsCompleted)
        {
            backlog.Slow = true;

            // Without a free slow slot the run keeps the one it has, which keeps the total bounded.
            if (await _slowSlots.WaitAsync(TimeSpan.Zero, CancellationToken.None).ConfigureAwait(false))
            {
                _ = slot.Release();
                slot = _slowSlots;
            }
        }

        await run.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await finished.CancelAsync().ConfigureAwait(false);
        backlog.Slow = _time.GetElapsedTime(started) >= _slowAfter;
        _ = slot.Release();
    }

    private void Abandon(OrganizationId organizationId, Backlog backlog)
    {
        List<(string Channel, int Dropped)> unreported = [];
        lock (_lock)
        {
            foreach ((string channel, ChannelBacklog waiting) in backlog.Channels)
            {
                if (waiting.Dropped > 0)
                {
                    unreported.Add((channel, waiting.Dropped));
                }
            }

            _ = _organizations.Remove(organizationId);
        }

        foreach ((string channel, int dropped) in unreported)
        {
            _onDropped(organizationId, channel, dropped);
        }
    }

    private sealed class Backlog
    {
        public Queue<(string Channel, string Payload, Func<CancellationToken, Task> Work)> Waiting { get; } = new();

        public HashSet<(string Channel, string Payload)> Keys { get; } = [];

        public Dictionary<string, ChannelBacklog> Channels { get; } = new(StringComparer.Ordinal);

        public Task Pump { get; set; } = Task.CompletedTask;

        // Written and read only by the organization's pump.
        public bool Slow { get; set; }
    }

    private sealed class ChannelBacklog(int limit)
    {
        public int Limit { get; } = limit;

        public int Count { get; set; }

        public int Dropped { get; set; }
    }
}
