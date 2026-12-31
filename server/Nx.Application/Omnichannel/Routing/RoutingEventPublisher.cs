// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Domain.Identifiers;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Best-effort realtime publication of routing changes; failures are logged and never propagated.</summary>
public sealed class RoutingEventPublisher
{
    private readonly IConversationStore _conversations;
    private readonly IConversationRealtimeNotifier _realtime;
    private readonly IRoutingRealtimeNotifier _routing;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="RoutingEventPublisher"/>.</summary>
    public RoutingEventPublisher(IConversationStore conversations, IConversationRealtimeNotifier realtime, IRoutingRealtimeNotifier routing, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(routing);
        ArgumentNullException.ThrowIfNull(logger);
        _conversations = conversations;
        _realtime = realtime;
        _routing = routing;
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

    /// <summary>Tells the members who lost the conversation when it was assigned; failures are logged and swallowed.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    public async Task PublishConversationRemovedAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> replacedAssigneeMemberIds,
        CancellationToken ct)
    {
        try
        {
            await ConversationRemovalPublishing
                .PublishAsync(_conversations, _realtime, organizationId, conversationId, replacedAssigneeMemberIds, ct)
                .ConfigureAwait(false);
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
            await _routing.PublishRoutingSettingsChangedAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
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
            await _routing.PublishAgentAvailabilityChangedAsync(organizationId, row, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, row.MemberId);
        }
    }
}
