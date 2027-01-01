// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Application.Internal;
using Nx.Domain.Identifiers;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Best-effort realtime publication of routing changes; failures are logged and never propagated.</summary>
public sealed class RoutingEventPublisher
{
    private readonly ConversationEventPublisher _conversations;
    private readonly IRoutingRealtimeNotifier _routing;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="RoutingEventPublisher"/>.</summary>
    public RoutingEventPublisher(ConversationEventPublisher conversations, IRoutingRealtimeNotifier routing, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(routing);
        ArgumentNullException.ThrowIfNull(logger);
        _conversations = conversations;
        _routing = routing;
        _logger = logger;
    }

    /// <summary>Publishes the current summary of a conversation to its audience; failures are logged and swallowed.</summary>
    public Task PublishConversationChangedAsync(OrganizationId organizationId, Guid conversationId)
        => _conversations.PublishConversationChangedAsync(organizationId, conversationId);

    /// <summary>Tells the members who lost the conversation when it was assigned; failures are logged and swallowed.</summary>
    public Task PublishConversationRemovedAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> replacedAssigneeMemberIds)
        => _conversations.PublishConversationRemovedAsync(organizationId, conversationId, replacedAssigneeMemberIds);

    /// <summary>Publishes a routing settings change of a channel account; failures are logged and swallowed.</summary>
    public Task PublishSettingsChangedAsync(OrganizationId organizationId, Guid channelAccountId)
        => AfterCommit.PublishAsync(
            ct => _routing.PublishRoutingSettingsChangedAsync(organizationId, channelAccountId, ct),
            ex => _logger.RealtimePublishFailed(ex, organizationId.Value, channelAccountId));

    /// <summary>Publishes an agent availability change; failures are logged and swallowed.</summary>
    public Task PublishAvailabilityChangedAsync(OrganizationId organizationId, AgentAvailabilityRow row)
        => AfterCommit.PublishAsync(
            ct => _routing.PublishAgentAvailabilityChangedAsync(organizationId, row, ct),
            ex => _logger.RealtimePublishFailed(ex, organizationId.Value, row.MemberId));
}
