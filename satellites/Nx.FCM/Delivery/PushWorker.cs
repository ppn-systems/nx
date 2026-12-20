// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Push;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;
using Nx.FCM.Internal;

namespace Nx.FCM.Delivery;

/// <summary>
/// Drains <c>notification_outbox</c>: wakes on <c>nx_push</c> notifications, sweeps all organizations on connect and
/// every 15 seconds (retries, missed NOTIFYs, stale claims), and claims jobs per organization.
/// </summary>
internal sealed class PushWorker
{
    internal const string ChannelName = "nx_push";
    internal const int ClaimBatchSize = 100;

    private static readonly TimeSpan s_sweepInterval = TimeSpan.FromSeconds(15);

    /// <summary>A claim older than this is considered abandoned and returned to pending.</summary>
    internal static readonly TimeSpan StaleClaimAge = TimeSpan.FromMinutes(5);

    /// <summary>Hard deadline for dispatching one job; must stay at most half of <see cref="StaleClaimAge"/>.</summary>
    internal static readonly TimeSpan JobDispatchTimeout = TimeSpan.FromMinutes(2);

    /// <summary>Pending jobs due for longer than this are failed with code <c>expired</c> instead of being sent (owner-reviewable default).</summary>
    internal static readonly TimeSpan MaxJobAge = TimeSpan.FromHours(1);

    private readonly IPushDeliveryStore _store;
    private readonly IPostgresNotificationListener _listener;
    private readonly PushDispatcher _dispatcher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly TimeSpan _jobDispatchTimeout;
    private readonly Channel<OrganizationId> _queue = Channel.CreateUnbounded<OrganizationId>(new UnboundedChannelOptions { SingleReader = true });
    private readonly HashSet<Guid> _queued = [];
    private readonly Lock _queuedGate = new();

    public PushWorker(
        IPushDeliveryStore store,
        IPostgresNotificationListener listener,
        PushDispatcher dispatcher,
        TimeProvider timeProvider,
        ILogger logger,
        TimeSpan? jobDispatchTimeout = null)
    {
        _jobDispatchTimeout = jobDispatchTimeout ?? JobDispatchTimeout;
        _store = store;
        _listener = listener;
        _dispatcher = dispatcher;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task consumer = this.ConsumeAsync(stop.Token);
        Task sweeper = this.SweepLoopAsync(stop.Token);
        Task listenTask = _listener.RunAsync(
            [ChannelName],
            (_, payload, _) =>
            {
                // Payload is "<organization-guid>:<id-guid>" (ids only).
                int separator = payload.IndexOf(':', StringComparison.Ordinal);
                if (separator > 0 && Guid.TryParse(payload.AsSpan(0, separator), out Guid organization))
                {
                    this.Enqueue(new OrganizationId(organization));
                }

                return Task.CompletedTask;
            },
            this.SweepAsync,
            stop.Token);

        try
        {
            _ = await Task.WhenAny(consumer, sweeper, listenTask).ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            _ = _queue.Writer.TryComplete();
        }

        try
        {
            // A faulted component's own exception surfaces here first.
            await Task.WhenAll(consumer, sweeper, listenTask).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Siblings cancelled by the stop token.
        }

        if (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("A push worker component stopped unexpectedly.");
        }
    }

    internal void Enqueue(OrganizationId organization)
    {
        lock (_queuedGate)
        {
            if (!_queued.Add(organization.Value))
            {
                return;
            }
        }

        _ = _queue.Writer.TryWrite(organization);
    }

    /// <summary>Processes one batch for the organization; returns <see langword="true"/> when the batch was full (more may be pending).</summary>
    internal async Task<bool> ProcessOrganizationAsync(OrganizationId organization, CancellationToken ct)
    {
        _ = await _store.ReleaseStaleClaimsAsync(organization, StaleClaimAge, ct).ConfigureAwait(false);
        int expired = await _store.ExpireStalePushJobsAsync(organization, MaxJobAge, ct).ConfigureAwait(false);
        if (expired > 0)
        {
            _logger.PushJobsExpired(organization.Value, expired);
        }

        IReadOnlyList<PushJob> jobs = await _store.ClaimPushJobsAsync(organization, ClaimBatchSize, ct).ConfigureAwait(false);
        if (jobs.Count == 0)
        {
            return false;
        }

        Task<PushJobOutcome?>[] tasks = new Task<PushJobOutcome?>[jobs.Count];
        for (int i = 0; i < jobs.Count; i++)
        {
            tasks[i] = this.DispatchSafeAsync(jobs[i], ct);
        }

        PushJobOutcome?[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
        List<PushJobOutcome> outcomes = new(results.Length);
        foreach (PushJobOutcome? result in results)
        {
            if (result is not null)
            {
                outcomes.Add(result);
            }
        }

        // A throw here propagates: rows stay 'sending' and the stale-claim sweep recovers them (at-least-once).
        await _store.RecordPushOutcomesAsync(organization, outcomes, ct).ConfigureAwait(false);
        return jobs.Count == ClaimBatchSize;
    }

    private async Task<PushJobOutcome?> DispatchSafeAsync(PushJob job, CancellationToken ct)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_jobDispatchTimeout);
        try
        {
            return await _dispatcher.DispatchAsync(job, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Left 'sending'; the stale-claim sweep recovers it (at-least-once).
            _logger.PushJobDispatchTimedOut(job.Entry.Id);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // The claim stays 'sending' and is recovered by the stale-claim sweep.
            _logger.PushJobDispatchFailed(job.Entry.Id, ex.GetType().Name);
            return null;
        }
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        try
        {
            await foreach (OrganizationId organization in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                lock (_queuedGate)
                {
                    _ = _queued.Remove(organization.Value);
                }

                try
                {
                    bool more = await this.ProcessOrganizationAsync(organization, ct).ConfigureAwait(false);
                    if (more)
                    {
                        // Tail of the queue: every organization queued meanwhile gets a turn first.
                        this.Enqueue(organization);
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException && !(ex is OperationCanceledException && ct.IsCancellationRequested))
                {
                    _logger.PushOrganizationFailed(organization.Value, ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private async Task SweepLoopAsync(CancellationToken ct)
    {
        using PeriodicTimer timer = new(s_sweepInterval, _timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                await this.SweepAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private async Task SweepAsync(CancellationToken ct)
    {
        try
        {
            foreach (OrganizationId organization in await _store.ListOrganizationIdsAsync(ct).ConfigureAwait(false))
            {
                this.Enqueue(organization);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            _logger.PushSweepFailed(ex.GetType().Name);
        }
    }
}
