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
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Storage;
using Nx.Contracts.Storage;
using Nx.Infrastructure.Omnichannel;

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

    private readonly IChannelRegistryStore _registry;
    private readonly IInboundEventStore _inboundEvents;
    private readonly IInboundMessageStore _inboundMessages;
    private readonly IMediaObjectStore _media;
    private readonly IConversationStore _conversations;
    private readonly IMessageStore _messages;
    private readonly IMessageStateStore _messageStates;
    private readonly IPostgresNotificationListener _listener;
    private readonly IOmnichannelRealtimeNotifier _realtime;
    private readonly TimeProvider _time;
    private readonly TimeSpan _sweepInterval;
    private readonly ILogger _logger;
    private readonly IOmniRoutingService? _routing;
    private readonly IOmniInboxQueryStore? _inbox;
    private readonly SemaphoreSlim _gate = new(1, 1);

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
        IOmniRoutingService? routing = null,
        IOmniInboxQueryStore? inbox = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(inboundEvents);
        ArgumentNullException.ThrowIfNull(inboundMessages);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(messageStates);
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sweepInterval, TimeSpan.Zero);

        _registry = registry;
        _inboundEvents = inboundEvents;
        _inboundMessages = inboundMessages;
        _media = media;
        _conversations = conversations;
        _messages = messages;
        _messageStates = messageStates;
        _listener = listener;
        _realtime = realtime;
        _time = time;
        _sweepInterval = sweepInterval;
        _logger = logger;
        _routing = routing;
        _inbox = inbox;
    }

    /// <summary>Runs until <paramref name="ct"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        Task listen = _listener.RunAsync([InboundChannel], this.OnNotificationAsync, this.SweepAsync, ct);
        Task periodic = this.PeriodicSweepAsync(ct);
        try
        {
            await Task.WhenAll(listen, periodic).ConfigureAwait(false);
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
                IReadOnlyList<InboundEventRecord> batch = await _inboundEvents
                    .ClaimInboundEventsAsync(organizationId, ClaimBatchSize, ct)
                    .ConfigureAwait(false);
                if (batch.Count == 0)
                {
                    break;
                }

                int succeeded = 0;
                for (int i = 0; i < batch.Count; i++)
                {
                    ProcessOutcome outcome = await this.ProcessEventAsync(organizationId, batch[i], ct).ConfigureAwait(false);
                    if (outcome != ProcessOutcome.Failed)
                    {
                        succeeded++;
                    }

                    if (outcome == ProcessOutcome.Created)
                    {
                        created++;
                    }
                }

                _logger.InboundBatch(organizationId.Value, succeeded, created);
                if (succeeded == 0)
                {
                    // Failed events were released for retry; the next notification or sweep picks them up again.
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

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A poisonous event must be recorded and retried without stopping the worker.")]
    private async Task<ProcessOutcome> ProcessEventAsync(OrganizationId organizationId, InboundEventRecord inbound, CancellationToken ct)
    {
        ZaloInboundPayload? payload = ZaloInboundTranslator.TryParse(inbound, out string error);
        if (payload is null)
        {
            await this.FailAsync(organizationId, inbound, error, ct).ConfigureAwait(false);
            return ProcessOutcome.Failed;
        }

        if (ZaloInboundTranslator.IsAction(payload))
        {
            return await this.ApplyActionAsync(organizationId, inbound, payload, ct).ConfigureAwait(false);
        }

        ApplyInboundResult result;
        try
        {
            // The object must exist in this organization as committed OmniMedia; the tenant-scoped lookup also rejects another org's id.
            StorageObjectRecord? media = null;
            Guid mediaId = ZaloInboundTranslator.MediaObjectId(payload);
            if (mediaId != Guid.Empty)
            {
                StorageObjectRecord? found = await _media.GetMediaObjectAsync(organizationId, mediaId, ct).ConfigureAwait(false);
                media = found is { Purpose: StorageObjectPurpose.OmniMedia, Status: StorageObjectStatus.Committed } ? found : null;
            }

            InboundMessageInput input = ZaloInboundTranslator.Build(inbound, payload, _time, media);
            result = await _inboundMessages.ApplyInboundMessageAsync(organizationId, input, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            await this.FailAsync(organizationId, inbound, ex.GetType().Name, ct).ConfigureAwait(false);
            return ProcessOutcome.Failed;
        }

        // The row is committed; mark the event processed before fanning out so a push failure never replays the apply.
        await _inboundEvents.MarkInboundEventProcessedAsync(organizationId, inbound.Id, ct).ConfigureAwait(false);
        if (!result.Created)
        {
            return ProcessOutcome.Replayed;
        }

        await this.RouteAsync(organizationId, result, ct).ConfigureAwait(false);
        await this.PublishAsync(organizationId, result, ct).ConfigureAwait(false);
        if (result.ContactChanged)
        {
            await this.PublishContactAsync(organizationId, result, ct).ConfigureAwait(false);
        }

        return ProcessOutcome.Created;
    }

    // A customer recall or reaction updates the target message; the delivery relay (nx_omni_delivery) fans the change out.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A poisonous event must be recorded and retried without stopping the worker.")]
    private async Task<ProcessOutcome> ApplyActionAsync(
        OrganizationId organizationId,
        InboundEventRecord inbound,
        ZaloInboundPayload payload,
        CancellationToken ct)
    {
        try
        {
            bool changed = string.Equals(payload.Kind, ZaloInboundPayload.KindRecall, StringComparison.Ordinal)
                ? await _messageStates
                    .MarkRecalledByProviderIdAsync(organizationId, inbound.ChannelAccountId, payload.ThreadId, payload.TargetMsgId, _time.GetUtcNow(), ct)
                    .ConfigureAwait(false)
                : await _messageStates
                    .SetReactionByProviderIdAsync(
                        organizationId,
                        inbound.ChannelAccountId,
                        payload.ThreadId,
                        payload.TargetMsgId,
                        Enum.IsDefined((Reaction)payload.Reaction) ? (Reaction)payload.Reaction : Reaction.None,
                        ct)
                    .ConfigureAwait(false);
            await _inboundEvents.MarkInboundEventProcessedAsync(organizationId, inbound.Id, ct).ConfigureAwait(false);
            return changed ? ProcessOutcome.Created : ProcessOutcome.Replayed;
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            await this.FailAsync(organizationId, inbound, ex.GetType().Name, ct).ConfigureAwait(false);
            return ProcessOutcome.Failed;
        }
    }

    // Automatic distribution runs only when this call created the inbound row (exactly-once effect); an already
    // assigned conversation is left alone by the service, so replays and follow-up messages never re-route.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A routing failure must not stop inbound processing; the routing worker retries queued conversations.")]
    private async Task RouteAsync(OrganizationId organizationId, ApplyInboundResult result, CancellationToken ct)
    {
        if (_routing is null)
        {
            return;
        }

        try
        {
            _ = await _routing.RouteConversationAsync(organizationId, result.ConversationId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RelayFailed(ex, "inbound_route");
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task PublishAsync(OrganizationId organizationId, ApplyInboundResult result, CancellationToken ct)
    {
        try
        {
            OmniMessageRecord? message = await _messages
                .GetMessageBySeqAsync(organizationId, result.ConversationId, result.Seq, ct)
                .ConfigureAwait(false);
            if (message is not null)
            {
                await _realtime.PublishOmniMessageAsync(organizationId, message, ct).ConfigureAwait(false);
            }

            OmniConversationSummary? summary = await _conversations
                .GetConversationSummaryAsync(organizationId, MemberId.Empty, result.ConversationId, ct)
                .ConfigureAwait(false);
            if (summary is not null)
            {
                await _realtime.PublishOmniConversationChangedAsync(organizationId, summary, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RelayFailed(ex, "inbound_publish");
        }
    }

    // Published once, after commit and after the message publish, only when this call changed the detected phone.
    // Neither the phone nor any name reaches a log line.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through GetContact.")]
    private async Task PublishContactAsync(OrganizationId organizationId, ApplyInboundResult result, CancellationToken ct)
    {
        if (_inbox is null)
        {
            return;
        }

        try
        {
            OmniConversationRecord? conversation = await _conversations
                .GetConversationAsync(organizationId, result.ConversationId, ct)
                .ConfigureAwait(false);
            OmniContactProfile? contact = conversation is null
                ? null
                : await _inbox.GetContactAsync(organizationId, conversation.ContactId, ct).ConfigureAwait(false);
            if (contact is null)
            {
                return;
            }

            IReadOnlyList<OmniConversationSummary> rows = await _inbox
                .GetRowsAsync(organizationId, MemberId.Empty, contact.ConversationIds, ct)
                .ConfigureAwait(false);
            await _realtime.PublishOmniContactChangedAsync(organizationId, contact, rows, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RelayFailed(ex, "inbound_contact_publish");
        }
    }

    private async Task FailAsync(OrganizationId organizationId, InboundEventRecord inbound, string reason, CancellationToken ct)
    {
        _logger.InboundEventFailed(organizationId.Value, inbound.Id, inbound.Attempts, reason);
        await _inboundEvents.MarkInboundEventFailedAsync(organizationId, inbound.Id, reason, ct).ConfigureAwait(false);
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

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failing sweep must not stop the periodic loop.")]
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

    private enum ProcessOutcome
    {
        Created,
        Replayed,
        Failed,
    }
}
