// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Abstractions.Omnichannel.Conversations;

/// <summary>
/// Pushes changes of conversations and their messages to connected agents. Implementations deliver only after the change committed
/// and are best-effort: clients converge through the sync operations.
/// </summary>
public interface IConversationRealtimeNotifier
{
    /// <summary>Publishes a message (including internal notes and delivery-state changes) to agents holding conversation read access in the organization.</summary>
    Task PublishChannelMessageAsync(OrganizationId organizationId, ChannelMessageRecord message, CancellationToken ct = default);

    /// <summary>Publishes a conversation change to the organization's omnichannel group; per-member read fields (last read sequence, unread count) are not meaningful on group events and are sent as zero; clients merge the push without touching their own read state.</summary>
    Task PublishConversationChangedAsync(OrganizationId organizationId, ConversationSummary conversation, CancellationToken ct = default);

    /// <summary>
    /// Tells the members who could see the conversation before its assignees were replaced and cannot now that it is
    /// theirs no longer, by id only. <paramref name="replacedAssigneeMemberIds"/> are the assignees the change replaced.
    /// Returns <see langword="true"/> when the assignees changed again while this was being sent: the event can then
    /// have reached a member after the change that gave the conversation back, and the caller publishes it once more.
    /// </summary>
    Task<bool> PublishConversationRemovedAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> replacedAssigneeMemberIds,
        CancellationToken ct = default);

    /// <summary>
    /// Publishes one customer message and then its conversation, resolving the audience once for both. Either part is
    /// skipped when <see langword="null"/>; a failure of one does not stop the other. Both must belong to the same
    /// conversation and have been read after the change committed.
    /// </summary>
    Task PublishMessageAndConversationAsync(
        OrganizationId organizationId,
        ChannelMessageRecord? message,
        ConversationSummary? conversation,
        CancellationToken ct = default);

    /// <summary>Publishes the pin, mute and manual-unread state of a conversation to the audience of that conversation.</summary>
    Task PublishConversationMarkerChangedAsync(OrganizationId organizationId, Guid conversationId, ConversationMarkerState state, CancellationToken ct = default);

    /// <summary>Publishes a conversation after its tag set changed, carrying <paramref name="tagIds"/> and honouring per-connection visibility.</summary>
    Task PublishConversationTagsChangedAsync(
        OrganizationId organizationId,
        ConversationSummary conversation,
        IReadOnlyList<Guid> tagIds,
        CancellationToken ct = default);

    /// <summary>Pushes a changed poll to everyone who sees the conversation; never a message, so nothing counts as unread.</summary>
    Task PublishChannelPollChangedAsync(OrganizationId organizationId, ChannelMessageRecord message, CancellationToken ct = default);

    /// <summary>Publishes a conversation-scoped live signal to the audience of that conversation.</summary>
    Task PublishChannelLiveSignalAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        Guid conversationId,
        ChannelLiveSignalKind kind,
        string summaryCode,
        long occurredAtUnixMs,
        CancellationToken ct = default);

    /// <summary>Pushes a changed friend request card to everyone who sees the conversation; never a message.</summary>
    Task PublishChannelFriendInviteChangedAsync(OrganizationId organizationId, ChannelMessageRecord message, CancellationToken ct = default);
}
