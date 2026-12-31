// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbound;

namespace Nx.Host.Omnichannel;

/// <summary>Result of processing one claimed inbound event.</summary>
internal enum InboundEventOutcome
{
    Created,
    Replayed,
    Failed,
    DeadLettered,
    Dropped,
}

/// <summary>Turns one claimed <c>omni_inbound_event</c> row into a conversation message; the post-commit fan-out is <see cref="IInboundMessageFanOut"/>.</summary>
internal sealed class InboundEventProcessor
{
    private readonly IInboundEventStore _inboundEvents;
    private readonly InboundEventApplier _applier;
    private readonly ILogger _logger;
    private readonly IInboundMessageFanOut _fanOut;
    private readonly InboundRetryPolicy _policy;

    /// <summary>Failure code recorded when the channel account kind has no capability row.</summary>
    public const string UnsupportedChannelKindError = "unsupported_channel_kind";

    /// <summary>Initializes a new <see cref="InboundEventProcessor"/>.</summary>
    public InboundEventProcessor(
        IInboundEventStore inboundEvents,
        InboundEventApplier applier,
        ILogger logger,
        IInboundMessageFanOut fanOut,
        InboundRetryPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(inboundEvents);
        ArgumentNullException.ThrowIfNull(applier);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(fanOut);
        ArgumentNullException.ThrowIfNull(policy);

        _inboundEvents = inboundEvents;
        _applier = applier;
        _logger = logger;
        _fanOut = fanOut;
        _policy = policy;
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

        InboundHandling handling;
        try
        {
            handling = await _applier.ApplyAsync(organizationId, inbound, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            return await this.FailTransientAsync(organizationId, inbound, ex.GetType().Name, ct).ConfigureAwait(false);
        }

        if (handling.DeadLetterCode is not null)
        {
            // A structurally invalid payload can never succeed; retrying would only hide the lost message.
            await this.DeadLetterAsync(organizationId, inbound, handling.DeadLetterCode, ct).ConfigureAwait(false);
            return InboundEventOutcome.DeadLettered;
        }

        if (handling.IsDropped)
        {
            await _inboundEvents.MarkInboundEventProcessedAsync(organizationId, inbound.Id, ct).ConfigureAwait(false);
            _logger.InboundEventDropped(inbound.Id, inbound.ChannelAccountId);
            return InboundEventOutcome.Dropped;
        }

        // The row is committed; mark the event processed before fanning out so a push failure never replays the apply.
        await _inboundEvents.MarkInboundEventProcessedAsync(organizationId, inbound.Id, ct).ConfigureAwait(false);
        ApplyInboundResult result = handling.Result!.Value;
        if (!result.Created && !result.SummaryChanged)
        {
            return InboundEventOutcome.Replayed;
        }

        await _fanOut.PublishCommittedAsync(organizationId, result, ct).ConfigureAwait(false);
        return InboundEventOutcome.Created;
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
