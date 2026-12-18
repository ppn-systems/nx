// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>Result of processing one claimed inbound event.</summary>
internal enum InboundEventOutcome
{
    Created,
    Replayed,
    Failed,
    DeadLettered,
}

/// <summary>Turns one claimed <c>omni_inbound_event</c> row into a conversation message (or recall/reaction) and fans it out.</summary>
internal sealed class InboundEventProcessor
{
    private readonly IInboundEventStore _inboundEvents;
    private readonly IInboundMessageStore _inboundMessages;
    private readonly IMediaObjectStore _media;
    private readonly IConversationStore _conversations;
    private readonly IMessageStore _messages;
    private readonly IMessageStateStore _messageStates;
    private readonly IOmnichannelRealtimeNotifier _realtime;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly IRoutingService? _routing;
    private readonly IInboxQueryStore? _inbox;
    private readonly InboundRetryPolicy _policy;

    /// <summary>Initializes a new <see cref="InboundEventProcessor"/>.</summary>
    public InboundEventProcessor(
        IInboundEventStore inboundEvents,
        IInboundMessageStore inboundMessages,
        IMediaObjectStore media,
        IConversationStore conversations,
        IMessageStore messages,
        IMessageStateStore messageStates,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILogger logger,
        IRoutingService? routing = null,
        IInboxQueryStore? inbox = null,
        InboundRetryPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(inboundEvents);
        ArgumentNullException.ThrowIfNull(inboundMessages);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(messageStates);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _inboundEvents = inboundEvents;
        _inboundMessages = inboundMessages;
        _media = media;
        _conversations = conversations;
        _messages = messages;
        _messageStates = messageStates;
        _realtime = realtime;
        _time = time;
        _logger = logger;
        _routing = routing;
        _inbox = inbox;
        _policy = policy ?? InboundRetryPolicy.Default;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A poisonous event must be recorded and retried without stopping the worker.")]
    public async Task<InboundEventOutcome> ProcessAsync(OrganizationId organizationId, InboundEventRecord inbound, CancellationToken ct)
    {
        if (_policy.IsAlreadyExhausted(inbound.Attempts))
        {
            // Crash-loop guard: stale-lease reclaims also count as attempts, so a payload that kills the process ends here.
            await this.DeadLetterAsync(organizationId, inbound, "retry_exhausted", ct).ConfigureAwait(false);
            return InboundEventOutcome.DeadLettered;
        }

        ZaloInboundPayload? payload = ZaloInboundTranslator.TryParse(inbound, out string error);
        if (payload is null)
        {
            // A structurally invalid payload can never succeed; retrying would only hide the lost message.
            await this.DeadLetterAsync(organizationId, inbound, error, ct).ConfigureAwait(false);
            return InboundEventOutcome.DeadLettered;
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
            return await this.FailTransientAsync(organizationId, inbound, ex.GetType().Name, ct).ConfigureAwait(false);
        }

        // The row is committed; mark the event processed before fanning out so a push failure never replays the apply.
        await _inboundEvents.MarkInboundEventProcessedAsync(organizationId, inbound.Id, ct).ConfigureAwait(false);
        if (!result.Created)
        {
            return InboundEventOutcome.Replayed;
        }

        await this.RouteAsync(organizationId, result, ct).ConfigureAwait(false);
        await this.PublishAsync(organizationId, result, ct).ConfigureAwait(false);
        if (result.ContactChanged)
        {
            await this.PublishContactAsync(organizationId, result, ct).ConfigureAwait(false);
        }

        return InboundEventOutcome.Created;
    }

    // A customer recall or reaction updates the target message; the delivery relay (nx_omni_delivery) fans the change out.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A poisonous event must be recorded and retried without stopping the worker.")]
    private async Task<InboundEventOutcome> ApplyActionAsync(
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
            return changed ? InboundEventOutcome.Created : InboundEventOutcome.Replayed;
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            return await this.FailTransientAsync(organizationId, inbound, ex.GetType().Name, ct).ConfigureAwait(false);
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
            ChannelMessageRecord? message = await _messages
                .GetMessageBySeqAsync(organizationId, result.ConversationId, result.Seq, ct)
                .ConfigureAwait(false);
            if (message is not null)
            {
                await _realtime.PublishChannelMessageAsync(organizationId, message, ct).ConfigureAwait(false);
            }

            ConversationSummary? summary = await _conversations
                .GetConversationSummaryAsync(organizationId, MemberId.Empty, result.ConversationId, ct)
                .ConfigureAwait(false);
            if (summary is not null)
            {
                await _realtime.PublishConversationChangedAsync(organizationId, summary, ct).ConfigureAwait(false);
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
            ConversationRecord? conversation = await _conversations
                .GetConversationAsync(organizationId, result.ConversationId, ct)
                .ConfigureAwait(false);
            ContactProfile? contact = conversation is null
                ? null
                : await _inbox.GetContactAsync(organizationId, conversation.ContactId, ct).ConfigureAwait(false);
            if (contact is null)
            {
                return;
            }

            IReadOnlyList<ConversationSummary> rows = await _inbox
                .GetRowsAsync(organizationId, MemberId.Empty, contact.ConversationIds, ct)
                .ConfigureAwait(false);
            await _realtime.PublishChannelContactChangedAsync(organizationId, contact, rows, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RelayFailed(ex, "inbound_contact_publish");
        }
    }

    // Only the exception type name reaches last_error and the log; never a message, payload fragment or name.
    private async Task<InboundEventOutcome> FailTransientAsync(
        OrganizationId organizationId,
        InboundEventRecord inbound,
        string typeName,
        CancellationToken ct)
    {
        if (_policy.IsExhaustedAfterFailure(inbound.Attempts))
        {
            await this.DeadLetterAsync(organizationId, inbound, "retry_exhausted:" + typeName, ct).ConfigureAwait(false);
            return InboundEventOutcome.DeadLettered;
        }

        _logger.InboundEventFailed(organizationId.Value, inbound.Id, inbound.Attempts, typeName);
        await _inboundEvents
            .ReleaseInboundEventAsync(organizationId, inbound.Id, typeName, _policy.DelayAfterAttempt(inbound.Attempts), ct)
            .ConfigureAwait(false);
        return InboundEventOutcome.Failed;
    }

    private async Task DeadLetterAsync(OrganizationId organizationId, InboundEventRecord inbound, string code, CancellationToken ct)
    {
        await _inboundEvents.DeadLetterInboundEventAsync(organizationId, inbound.Id, code, ct).ConfigureAwait(false);
        _logger.InboundEventDeadLettered(organizationId.Value, inbound.Id, inbound.Attempts, code);
    }
}
