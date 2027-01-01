// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Application.Internal;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Application.Omnichannel;

/// <summary>Best-effort realtime fan-out of omnichannel message and conversation changes after a commit.</summary>
public sealed class ConversationEventPublisher
{
    private readonly IConversationStore _conversations;
    private readonly IConversationRealtimeNotifier _realtime;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="ConversationEventPublisher"/>.</summary>
    public ConversationEventPublisher(IConversationStore conversations, IConversationRealtimeNotifier realtime, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(logger);

        _conversations = conversations;
        _realtime = realtime;
        _logger = logger;
    }

    /// <summary>Publishes a new message to the conversation audience; failures are logged, never thrown.</summary>
    public Task PublishMessageAsync(OrganizationId organizationId, ChannelMessageRecord message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return AfterCommit.PublishAsync(
            ct => _realtime.PublishChannelMessageAsync(organizationId, message, ct),
            ex => _logger.RealtimePublishFailed(ex, organizationId.Value, message.ConversationId));
    }

    /// <summary>Publishes the current conversation summary to the conversation audience; failures are logged, never thrown.</summary>
    public Task PublishConversationChangedAsync(OrganizationId organizationId, Guid conversationId)
        => AfterCommit.PublishAsync(
            ct => ConversationSummaryPublishing.PublishChangedAsync(_conversations, _realtime, organizationId, conversationId, ct),
            ex => _logger.RealtimePublishFailed(ex, organizationId.Value, conversationId));

    /// <summary>
    /// Tells the members who lost the conversation when its assignees were replaced; failures are logged, never thrown.
    /// </summary>
    public Task PublishConversationRemovedAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> replacedAssigneeMemberIds)
        => AfterCommit.PublishAsync(
            ct => ConversationRemovalPublishing.PublishAsync(
                _conversations, _realtime, organizationId, conversationId, replacedAssigneeMemberIds, ct),
            ex => _logger.RealtimePublishFailed(ex, organizationId.Value, conversationId));
}
