// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;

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
            await ConversationSummaryPublishing.PublishChangedAsync(_conversations, _realtime, organizationId, conversationId, ct).ConfigureAwait(false);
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
