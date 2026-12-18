// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Application.Omnichannel;

/// <summary>Best-effort realtime fan-out of omnichannel message and conversation changes after a commit.</summary>
public sealed class ConversationEventPublisher
{
    private readonly IConversationStore _conversations;
    private readonly IOmnichannelRealtimeNotifier _realtime;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="ConversationEventPublisher"/>.</summary>
    public ConversationEventPublisher(IConversationStore conversations, IOmnichannelRealtimeNotifier realtime, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(logger);

        _conversations = conversations;
        _realtime = realtime;
        _logger = logger;
    }

    /// <summary>Publishes a new message to the conversation audience; failures are logged, never thrown.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    public async Task PublishMessageAsync(OrganizationId organizationId, OmniMessageRecord message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);

        try
        {
            await _realtime.PublishOmniMessageAsync(organizationId, message, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, message.ConversationId);
        }
    }

    /// <summary>Publishes the current conversation summary to the conversation audience; failures are logged, never thrown.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    public async Task PublishConversationChangedAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct)
    {
        try
        {
            OmniConversationSummary? summary = await _conversations
                .GetConversationSummaryAsync(organizationId, MemberId.Empty, conversationId, ct)
                .ConfigureAwait(false);
            if (summary is not null)
            {
                await _realtime.PublishOmniConversationChangedAsync(organizationId, summary, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, conversationId);
        }
    }
}
