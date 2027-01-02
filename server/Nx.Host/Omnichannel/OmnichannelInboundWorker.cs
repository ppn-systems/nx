// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Application.Omnichannel.Inbound;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence;

namespace Nx.Host.Omnichannel;

/// <summary>Turns <c>omni_inbound_event</c> rows into conversations and messages and pushes them to agents; wakes on <c>nx_omni_inbound</c> and a periodic sweep.</summary>
internal sealed class OmnichannelInboundWorker : IDisposable
{
    /// <summary>Organizations processed at the same time on one node; bounded so the shared Npgsql pool keeps headroom for request handlers.</summary>
    public const int MaxParallelOrganizations = 4;
    private const int ClaimBatchSize = 50;

    private readonly IOrganizationDirectory _organizations;
    private readonly IInboundEventStore _inboundEvents;
    private readonly InboundDeadLetterReporter _deadLetters;
    private readonly InboundPayloadRedactor _redactor;
    private readonly IPostgresNotificationListener _listener;
    private readonly InboundEventProcessor _processor;
    private readonly TimeProvider _time;
    private readonly TimeSpan _sweepInterval;
    private readonly ILogger _logger;
    private readonly OrganizationWorkGate _gate = new(MaxParallelOrganizations);

    /// <summary>Initializes a new <see cref="OmnichannelInboundWorker"/>.</summary>
    public OmnichannelInboundWorker(
        IOrganizationDirectory organizations,
        IInboundEventStore inboundEvents,
        IInboundMessageStore inboundMessages,
        IMediaObjectStore media,
        IConversationStore conversations,
        IChannelMessageStore messages,
        IPostgresNotificationListener listener,
        IConversationRealtimeNotifier realtime,
        IContactRealtimeNotifier contacts,
        IDealRealtimeNotifier deals,
        TimeProvider time,
        TimeSpan sweepInterval,
        ILogger logger,
        IRoutingService routing,
        IInboxStore inbox)
    {
        ArgumentNullException.ThrowIfNull(organizations);
        ArgumentNullException.ThrowIfNull(inboundEvents);
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sweepInterval, TimeSpan.Zero);

        _organizations = organizations;
        _inboundEvents = inboundEvents;
        _deadLetters = new InboundDeadLetterReporter(inboundEvents, time, logger);
        _redactor = new InboundPayloadRedactor(inboundEvents, time, logger);
        _listener = listener;
        _time = time;
        _sweepInterval = sweepInterval;
        _logger = logger;
        _processor = new InboundEventProcessor(inboundEvents, new InboundEventApplier(inboundMessages, media, time, logger), logger, new InboundMessageFanOut(conversations, messages, realtime, contacts, deals, logger, routing, inbox), InboundRetryPolicy.Default);
    }

    /// <summary>Runs until <paramref name="ct"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await Task.WhenAll(this.ListenAsync(ct), this.PeriodicSweepAsync(ct)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
        finally
        {
            await _gate.WhenIdleAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Processes the pending events of every organization.</summary>
    public async Task SweepAsync(CancellationToken ct)
    {
        IReadOnlyList<OrganizationId> organizations = await _organizations.ListOrganizationIdsAsync(ct).ConfigureAwait(false);
        await Parallel.ForEachAsync(
            organizations,
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelOrganizations, CancellationToken = ct },
            (organizationId, token) => new ValueTask(this.SweepOrganizationAsync(organizationId, token))).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    /// <summary>Claims and processes pending events of one organization until a batch makes no progress.</summary>
    /// <returns>The number of messages created.</returns>
    public Task<int> ProcessOrganizationAsync(OrganizationId organizationId, CancellationToken ct)
        => _gate.RunAsync(organizationId, token => this.ClaimAndProcessAsync(organizationId, token), ct);

    private async Task<int> ClaimAndProcessAsync(OrganizationId organizationId, CancellationToken ct)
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
            foreach (InboundEventRecord inbound in batch)
            {
                InboundEventOutcome outcome = await _processor.ProcessAsync(organizationId, inbound, ct).ConfigureAwait(false);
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

    private Task SweepOrganizationAsync(OrganizationId organizationId, CancellationToken ct)
        => _gate.RunAsync(organizationId, async token =>
        {
            await this.DrainScheduledAsync(organizationId, token).ConfigureAwait(false);
            await _deadLetters.ReportIfDueAsync(organizationId, token).ConfigureAwait(false);
            await _redactor.RedactIfDueAsync(organizationId, token).ConfigureAwait(false);
            return 0;
        }, ct);

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One organization failing must not block the others.")]
    private async Task DrainScheduledAsync(OrganizationId organizationId, CancellationToken ct)
    {
        try
        {
            _ = await this.ClaimAndProcessAsync(organizationId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.InboundOrganizationFailed(organizationId.Value, ex.GetType().Name);
        }
    }

    // The sweep goes on without the listener, so a listener that is gone is told here and not at the stop.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The error is logged here and the periodic sweep goes on.")]
    private async Task ListenAsync(CancellationToken ct)
    {
        try
        {
            await _listener.RunAsync([NotificationChannels.Inbound], this.OnNotificationAsync, this.ScheduleSweepAsync, ct).ConfigureAwait(false);
            if (!ct.IsCancellationRequested)
            {
                _logger.InboundListenerEnded("none");
            }
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            _logger.InboundListenerEnded(ex.GetType().Name);

            // The only error PostgresNotificationListener lets out. It is told here like any other and still fails the run.
            if (ex is OutOfMemoryException)
            {
                throw;
            }
        }
    }

    // Catch-up after (re)connect: schedules every organization without waiting for the backlog.
    private async Task ScheduleSweepAsync(CancellationToken ct)
    {
        IReadOnlyList<OrganizationId> organizations = await _organizations.ListOrganizationIdsAsync(ct).ConfigureAwait(false);
        foreach (OrganizationId organizationId in organizations)
        {
            _gate.Schedule(organizationId, this.DrainScheduledAsync, ct);
        }
    }

    // Payloads are "<organization>:<event>" routing hints; the claim re-reads the tables. Never blocks the listener loop.
    private Task OnNotificationAsync(string _, string payload, CancellationToken ct)
    {
        int separator = payload.IndexOf(':', StringComparison.Ordinal);
        string organization = separator < 0 ? payload : payload[..separator];
        if (Guid.TryParse(organization, CultureInfo.InvariantCulture, out Guid organizationGuid))
        {
            _gate.Schedule(new OrganizationId(organizationGuid), this.DrainScheduledAsync, ct);
        }
        return Task.CompletedTask;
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
