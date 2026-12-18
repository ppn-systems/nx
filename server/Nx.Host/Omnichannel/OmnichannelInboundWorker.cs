// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Turns <c>omni_inbound_event</c> rows into conversations and messages and pushes them to agents.
/// Wakes on <c>nx_omni_inbound</c> notifications and a periodic fallback sweep. Effects (realtime pushes) run only
/// when the insert actually created the message, and only after the transaction committed.
/// </summary>
internal sealed class OmnichannelInboundWorker : IDisposable
{
    /// <summary>The PostgreSQL notification channel written by the inbound-event insert trigger.</summary>
    public const string InboundChannel = "nx_omni_inbound";

    private const int ClaimBatchSize = 50;
    private static readonly TimeSpan s_deadLetterReportInterval = TimeSpan.FromHours(1);

    private readonly IChannelRegistryStore _registry;
    private readonly IInboundEventStore _inboundEvents;
    private readonly IPostgresNotificationListener _listener;
    private readonly InboundEventProcessor _processor;
    private readonly TimeProvider _time;
    private readonly TimeSpan _sweepInterval;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<OrganizationId, DateTimeOffset> _lastBacklogReport = [];

    /// <summary>Initializes a new <see cref="OmnichannelInboundWorker"/>.</summary>
    public OmnichannelInboundWorker(
        IChannelRegistryStore registry,
        IInboundEventStore inboundEvents,
        IInboundMessageStore inboundMessages,
        IMediaObjectStore media,
        IConversationStore conversations,
        IMessageStore messages,
        IMessageStateStore messageStates,
        IPostgresNotificationListener listener,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        TimeSpan sweepInterval,
        ILogger logger,
        IRoutingService? routing = null,
        IInboxQueryStore? inbox = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(inboundEvents);
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sweepInterval, TimeSpan.Zero);

        _registry = registry;
        _inboundEvents = inboundEvents;
        _listener = listener;
        _time = time;
        _sweepInterval = sweepInterval;
        _logger = logger;
        _processor = new InboundEventProcessor(inboundEvents, inboundMessages, media, conversations, messages, messageStates, realtime, time, logger, routing, inbox);
    }

    /// <summary>Runs until <paramref name="ct"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await Task.WhenAll(_listener.RunAsync([InboundChannel], this.OnNotificationAsync, this.SweepAsync, ct), this.PeriodicSweepAsync(ct)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }

    /// <summary>Processes the pending events of every organization.</summary>
    public async Task SweepAsync(CancellationToken ct)
    {
        IReadOnlyList<OrganizationId> organizations = await _registry.ListOrganizationIdsAsync(ct).ConfigureAwait(false);
        for (int i = 0; i < organizations.Count; i++)
        {
            _ = await this.ProcessOrganizationAsync(organizations[i], ct).ConfigureAwait(false);
            await this.ReportDeadLetterBacklogAsync(organizations[i], ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    /// <summary>Claims and processes pending events of one organization until a batch makes no progress.</summary>
    /// <returns>The number of messages created.</returns>
    public async Task<int> ProcessOrganizationAsync(OrganizationId organizationId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            int created = 0;
            while (true)
            {
                IReadOnlyList<InboundEventRecord> batch = await _inboundEvents.ClaimInboundEventsAsync(organizationId, ClaimBatchSize, ct).ConfigureAwait(false);
                if (batch.Count == 0)
                {
                    break;
                }

                int succeeded = 0;
                int progressed = 0;
                for (int i = 0; i < batch.Count; i++)
                {
                    InboundEventOutcome outcome = await _processor.ProcessAsync(organizationId, batch[i], ct).ConfigureAwait(false);
                    succeeded += outcome is InboundEventOutcome.Created or InboundEventOutcome.Replayed ? 1 : 0;
                    progressed += outcome != InboundEventOutcome.Failed ? 1 : 0;
                    created += outcome == InboundEventOutcome.Created ? 1 : 0;
                }

                _logger.InboundBatch(organizationId.Value, succeeded, created);
                if (progressed == 0)
                {
                    // Every event was released with a delay; the next notification or sweep picks them up when due.
                    break;
                }
            }
            return created;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing backlog count must not stop the sweep of other organizations.")]
    private async Task ReportDeadLetterBacklogAsync(OrganizationId organizationId, CancellationToken ct)
    {
        try
        {
            int count = await _inboundEvents.CountDeadLetteredInboundEventsAsync(organizationId, ct).ConfigureAwait(false);
            DateTimeOffset now = _time.GetUtcNow();
            bool due;
            lock (_lastBacklogReport)
            {
                due = count > 0
                    && (!_lastBacklogReport.TryGetValue(organizationId, out DateTimeOffset last) || now - last >= s_deadLetterReportInterval);
                if (due)
                {
                    _lastBacklogReport[organizationId] = now;
                }
            }

            if (due)
            {
                _logger.InboundDeadLetterBacklog(organizationId.Value, count);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.SweepFailed(ex);
        }
    }

    // Payloads are "<organization>:<event>" routing hints; the sweep logic re-reads the tables.
    private async Task OnNotificationAsync(string channel, string payload, CancellationToken ct)
    {
        _ = channel;
        int separator = payload.IndexOf(':', StringComparison.Ordinal);
        string organization = separator < 0 ? payload : payload[..separator];
        if (Guid.TryParse(organization, CultureInfo.InvariantCulture, out Guid organizationGuid))
        {
            _ = await this.ProcessOrganizationAsync(new OrganizationId(organizationGuid), ct).ConfigureAwait(false);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing sweep must not stop the periodic loop.")]
    private async Task PeriodicSweepAsync(CancellationToken ct)
    {
        using PeriodicTimer timer = new(_sweepInterval, _time);
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            try
            {
                await this.SweepAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                _logger.SweepFailed(ex);
            }
        }
    }
}
