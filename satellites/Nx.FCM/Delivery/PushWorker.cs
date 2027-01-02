// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;
using Nx.FCM.Internal;
using Nx.Infrastructure.Persistence;

namespace Nx.FCM.Delivery;

/// <summary>
/// Drains <c>notification_outbox</c>: wakes on <c>nx_push</c> notifications, sweeps all organizations on connect and
/// every 15 seconds (retries, missed NOTIFYs, stale claims), and claims jobs per organization. Several organizations are
/// delivered in parallel; one organization never has two passes at once.
/// </summary>
internal sealed class PushWorker
{
    /// <summary>Upper bound of organizations delivered at the same time.</summary>
    internal const int MaxParallelOrganizations = 4;

    /// <summary>
    /// Upper bound of sends one organization holds or waits for at the global send gate. It is below the gate size, so a
    /// single organization with a slow provider cannot take every send slot.
    /// </summary>
    internal const int MaxSendsPerOrganization = 6;

    /// <summary>
    /// Jobs one pass claims. The parallel passes share the send slots while every job's deadline starts at the claim, so
    /// together they claim no more than 100 jobs.
    /// </summary>
    internal const int ClaimBatchSize = 100 / MaxParallelOrganizations;

    private static readonly TimeSpan s_sweepInterval = TimeSpan.FromSeconds(15);

    /// <summary>A claim older than this is considered abandoned and returned to pending.</summary>
    internal static readonly TimeSpan StaleClaimAge = TimeSpan.FromMinutes(5);

    /// <summary>Hard deadline for dispatching one job; must stay at most half of <see cref="StaleClaimAge"/>.</summary>
    internal static readonly TimeSpan JobDispatchTimeout = TimeSpan.FromMinutes(2);

    /// <summary>Pending jobs due for longer than this are failed with code <c>expired</c> instead of being sent (owner-reviewable default).</summary>
    internal static readonly TimeSpan MaxJobAge = TimeSpan.FromHours(1);

    /// <summary>
    /// How long a send that already started may still run after the stop signal. With <see cref="RecordLimit"/> the worker ends
    /// at most 20 s after it; <c>stop_grace_period</c> in <c>deploy/docker-compose.yml</c> is 45 s. Change them together.
    /// </summary>
    internal static readonly TimeSpan DrainTime = TimeSpan.FromSeconds(15);

    /// <summary>What the write of a batch's outcomes has left once the stop is set; the stop does not cancel it.</summary>
    internal static readonly TimeSpan RecordLimit = TimeSpan.FromSeconds(5);

    private readonly IPushDeliveryStore _store;
    private readonly IOrganizationDirectory _organizations;
    private readonly IPostgresNotificationListener _listener;
    private readonly PushDispatcher _dispatcher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly TimeSpan _jobDispatchTimeout;
    private readonly int _maxParallelOrganizations;
    private readonly Channel<OrganizationId> _queue = Channel.CreateUnbounded<OrganizationId>();
    private readonly HashSet<Guid> _queued = [];
    private readonly HashSet<Guid> _running = [];
    private readonly Lock _queuedGate = new();

    public PushWorker(
        IPushDeliveryStore store,
        IOrganizationDirectory organizations,
        IPostgresNotificationListener listener,
        PushDispatcher dispatcher,
        TimeProvider timeProvider,
        ILogger logger,
        TimeSpan? jobDispatchTimeout = null,
        int maxParallelOrganizations = MaxParallelOrganizations)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxParallelOrganizations);
        _maxParallelOrganizations = maxParallelOrganizations;
        _jobDispatchTimeout = jobDispatchTimeout ?? JobDispatchTimeout;
        _store = store;
        _organizations = organizations;
        _listener = listener;
        _dispatcher = dispatcher;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task[] consumers = new Task[_maxParallelOrganizations];
        for (int i = 0; i < consumers.Length; i++)
        {
            consumers[i] = this.ConsumeAsync(stop.Token);
        }

        Task sweeper = this.SweepLoopAsync(stop.Token);
        Task listenTask = _listener.RunAsync(
            [NotificationChannels.Push],
            (_, payload, _) =>
            {
                // Payload is the organization id only.
                if (Guid.TryParse(payload, out Guid organization))
                {
                    this.Enqueue(new OrganizationId(organization));
                }

                return Task.CompletedTask;
            },
            this.SweepAsync,
            stop.Token);

        try
        {
            _ = await Task.WhenAny([.. consumers, sweeper, listenTask]).ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            _ = _queue.Writer.TryComplete();
        }

        try
        {
            // A faulted component's own exception surfaces here first.
            await Task.WhenAll([.. consumers, sweeper, listenTask]).ConfigureAwait(false);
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
            // An organization with a running pass is written to the queue when that pass ends.
            if (!_queued.Add(organization.Value) || _running.Contains(organization.Value))
            {
                return;
            }
        }

        _ = _queue.Writer.TryWrite(organization);
    }

    /// <summary>Processes one batch for the organization; returns <see langword="true"/> when the batch was full (more may be pending).</summary>
    internal async Task<bool> ProcessOrganizationAsync(OrganizationId organization, CancellationToken ct)
    {
        PushClaim claim = await _store.ClaimPushJobsAsync(organization, StaleClaimAge, MaxJobAge, ClaimBatchSize, ct).ConfigureAwait(false);
        if (claim.Recovery.Expired > 0)
        {
            _logger.PushJobsExpired(organization.Value, claim.Recovery.Expired);
        }

        IReadOnlyList<PushJob> jobs = claim.Jobs;
        if (jobs.Count == 0)
        {
            return false;
        }

        // Cancels the sends that are still running DrainTime after the stop signal.
        using CancellationTokenSource drain = new(Timeout.InfiniteTimeSpan, _timeProvider);
        using CancellationTokenRegistration onStop = ct.Register(static state => ((CancellationTokenSource)state!).CancelAfter(DrainTime), drain);

        using SemaphoreSlim organizationGate = new(MaxSendsPerOrganization, MaxSendsPerOrganization);
        Task<PushJobOutcome?>[] tasks = new Task<PushJobOutcome?>[jobs.Count];
        for (int i = 0; i < jobs.Count; i++)
        {
            tasks[i] = this.DispatchSafeAsync(jobs[i], organizationGate, drain.Token, ct);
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
        await this.RecordAsync(organization, outcomes, ct).ConfigureAwait(false);
        return jobs.Count == ClaimBatchSize;
    }

    // Without a stop only the store's own command timeout bounds the write.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Logs the type of a write lost during a stop and rethrows.")]
    private async Task RecordAsync(OrganizationId organization, List<PushJobOutcome> outcomes, CancellationToken stop)
    {
        using CancellationTokenSource limit = new(Timeout.InfiniteTimeSpan, _timeProvider);
        using CancellationTokenRegistration onStop = stop.Register(
            static state => ((CancellationTokenSource)state!).CancelAfter(RecordLimit), limit);
        try
        {
            await _store.RecordPushOutcomesAsync(organization, outcomes, limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (stop.IsCancellationRequested)
        {
            _logger.PushOutcomesLostDuringStop(organization.Value, ex.GetType().Name);
            throw;
        }
    }

    private async Task<PushJobOutcome?> DispatchSafeAsync(PushJob job, SemaphoreSlim organizationGate, CancellationToken drain, CancellationToken stop)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(drain);
        deadline.CancelAfter(_jobDispatchTimeout);
        try
        {
            return await _dispatcher.DispatchAsync(job, organizationGate, stop, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (drain.IsCancellationRequested)
        {
            // The drain ended with no answer from any device: unknown, left 'sending' for the stale-claim sweep.
            return null;
        }
        catch (OperationCanceledException)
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
                    _ = _running.Add(organization.Value);
                }

                try
                {
                    bool more = await this.ProcessOrganizationAsync(organization, ct).ConfigureAwait(false);
                    if (more)
                    {
                        this.Enqueue(organization);
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException && !(ex is OperationCanceledException && ct.IsCancellationRequested))
                {
                    _logger.PushOrganizationFailed(organization.Value, ex.GetType().Name);
                }
                finally
                {
                    this.FinishPass(organization);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private void FinishPass(OrganizationId organization)
    {
        bool signalledAgain;
        lock (_queuedGate)
        {
            _ = _running.Remove(organization.Value);
            signalledAgain = _queued.Contains(organization.Value);
        }

        // Tail of the queue: every organization queued meanwhile gets a turn first.
        if (signalledAgain)
        {
            _ = _queue.Writer.TryWrite(organization);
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
            foreach (OrganizationId organization in await _organizations.ListOrganizationIdsAsync(ct).ConfigureAwait(false))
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
