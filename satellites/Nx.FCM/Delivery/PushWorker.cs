// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;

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
    private static readonly TimeSpan s_staleClaimAge = TimeSpan.FromMinutes(5);

    private readonly IPushDeliveryStore _store;
    private readonly IPostgresNotificationListener _listener;
    private readonly PushDispatcher _dispatcher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly Channel<OrganizationId> _queue = Channel.CreateUnbounded<OrganizationId>(new UnboundedChannelOptions { SingleReader = true });
    private readonly HashSet<Guid> _queued = [];
    private readonly Lock _queuedGate = new();

    public PushWorker(
        IPushDeliveryStore store,
        IPostgresNotificationListener listener,
        PushDispatcher dispatcher,
        TimeProvider timeProvider,
        ILogger logger)
    {
        _store = store;
        _listener = listener;
        _dispatcher = dispatcher;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        Task consumer = this.ConsumeAsync(ct);
        Task sweeper = this.SweepLoopAsync(ct);
        Task listenTask = _listener.RunAsync(
            [ChannelName],
            (_, payload, _) =>
            {
                // Payload is "<org-guid>:<id-guid>" (ids only).
                int separator = payload.IndexOf(':', StringComparison.Ordinal);
                if (separator > 0 && Guid.TryParse(payload.AsSpan(0, separator), out Guid org))
                {
                    this.Enqueue(new OrganizationId(org));
                }

                return Task.CompletedTask;
            },
            this.SweepAsync,
            ct);

        try
        {
            _ = await Task.WhenAny(consumer, sweeper, listenTask).ConfigureAwait(false);
        }
        finally
        {
            _ = _queue.Writer.TryComplete();
        }

        await Task.WhenAll(consumer, sweeper, listenTask).ConfigureAwait(false);
    }

    internal void Enqueue(OrganizationId org)
    {
        lock (_queuedGate)
        {
            if (!_queued.Add(org.Value))
            {
                return;
            }
        }

        _ = _queue.Writer.TryWrite(org);
    }

    internal async Task ProcessOrganizationAsync(OrganizationId org, CancellationToken ct)
    {
        _ = await _store.ReleaseStaleClaimsAsync(org, s_staleClaimAge, ct).ConfigureAwait(false);
        while (!ct.IsCancellationRequested)
        {
            IReadOnlyList<PushJob> jobs = await _store.ClaimPushJobsAsync(org, ClaimBatchSize, ct).ConfigureAwait(false);
            if (jobs.Count == 0)
            {
                return;
            }

            Task[] tasks = new Task[jobs.Count];
            for (int i = 0; i < jobs.Count; i++)
            {
                tasks[i] = this.DispatchSafeAsync(jobs[i], ct);
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);
            if (jobs.Count < ClaimBatchSize)
            {
                return;
            }
        }
    }

    private async Task DispatchSafeAsync(PushJob job, CancellationToken ct)
    {
        try
        {
            await _dispatcher.DispatchAsync(job, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // The claim stays 'sending' and is recovered by the stale-claim sweep.
            _logger.LogError("push job {JobId} dispatch failed: {ExceptionType}", job.Entry.Id, ex.GetType().Name);
        }
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        try
        {
            await foreach (OrganizationId org in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                lock (_queuedGate)
                {
                    _ = _queued.Remove(org.Value);
                }

                try
                {
                    await this.ProcessOrganizationAsync(org, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    _logger.LogError("push organization {OrganizationId} processing failed: {ExceptionType}", org.Value, ex.GetType().Name);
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
            foreach (OrganizationId org in await _store.ListOrganizationIdsAsync(ct).ConfigureAwait(false))
            {
                this.Enqueue(org);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            _logger.LogError("push sweep failed: {ExceptionType}", ex.GetType().Name);
        }
    }
}
