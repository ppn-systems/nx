// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Best-effort realtime publication of routing changes; failures are logged and never propagated.</summary>
public sealed class RoutingEventPublisher
{
    private readonly IConversationStore _conversations;
    private readonly IOmnichannelRealtimeNotifier _realtime;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="RoutingEventPublisher"/>.</summary>
    public RoutingEventPublisher(IConversationStore conversations, IOmnichannelRealtimeNotifier realtime, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(logger);
        _conversations = conversations;
        _realtime = realtime;
        _logger = logger;
    }

    /// <summary>Publishes the current summary of a conversation to its audience; failures are logged and swallowed.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    public async Task PublishConversationChangedAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct)
    {
        try
        {
            ConversationSummary? summary = await _conversations
                .GetConversationSummaryAsync(organizationId, MemberId.Empty, conversationId, ct)
                .ConfigureAwait(false);
            if (summary is not null)
            {
                await _realtime.PublishConversationChangedAsync(organizationId, summary, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, conversationId);
        }
    }

    /// <summary>Publishes a routing settings change of a channel account; failures are logged and swallowed.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    public async Task PublishSettingsChangedAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        try
        {
            await _realtime.PublishRoutingSettingsChangedAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, channelAccountId);
        }
    }

    /// <summary>Publishes an agent availability change; failures are logged and swallowed.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    public async Task PublishAvailabilityChangedAsync(OrganizationId organizationId, AgentAvailabilityRow row, CancellationToken ct)
    {
        try
        {
            await _realtime.PublishAgentAvailabilityChangedAsync(organizationId, row, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, row.MemberId);
        }
    }
}
