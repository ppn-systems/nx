// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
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
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    public async Task PublishMessageAsync(OrganizationId organizationId, ChannelMessageRecord message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);

        try
        {
            await _realtime.PublishChannelMessageAsync(organizationId, message, ct).ConfigureAwait(false);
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
            await ConversationSummaryPublishing.PublishChangedAsync(_conversations, _realtime, organizationId, conversationId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, conversationId);
        }
    }

    /// <summary>
    /// Tells the members who lost the conversation when its assignees were replaced; failures are logged, never thrown.
    /// </summary>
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
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, conversationId);
        }
    }
}
