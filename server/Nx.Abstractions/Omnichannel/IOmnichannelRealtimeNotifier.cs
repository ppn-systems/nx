// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Abstractions.Omnichannel;

/// <summary>
/// Pushes omnichannel changes to connected agents. Implementations deliver only after the change committed
/// and are best-effort: clients converge through the sync operations.
/// </summary>
public interface IOmnichannelRealtimeNotifier
{
    /// <summary>Publishes a message (including internal notes and delivery-state changes) to agents holding conversation read access in the organization.</summary>
    Task PublishChannelMessageAsync(OrganizationId organizationId, ChannelMessageRecord message, CancellationToken ct = default);

    /// <summary>Publishes a conversation change to the organization's omnichannel group; per-member read fields (last read sequence, unread count) are not meaningful on group events and are sent as zero; clients merge the push without touching their own read state.</summary>
    Task PublishConversationChangedAsync(OrganizationId organizationId, ConversationSummary conversation, CancellationToken ct = default);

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

    /// <summary>Publishes a channel account status change to the organization's omnichannel group.</summary>
    Task PublishChannelAccountStatusChangedAsync(OrganizationId organizationId, ChannelAccountRecord account, CancellationToken ct = default);

    /// <summary>Publishes a routing settings change notice to the organization's omnichannel group (ids only; clients re-read the settings).</summary>
    Task PublishRoutingSettingsChangedAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Publishes an agent availability change to the organization's omnichannel group.</summary>
    Task PublishAgentAvailabilityChangedAsync(OrganizationId organizationId, AgentAvailabilityRow agent, CancellationToken ct = default);

    /// <summary>Publishes a QR login update only to the connections of <paramref name="requestedByMemberId"/>.</summary>
    Task PublishQrLoginUpdatedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        QrLoginUpdate update,
        CancellationToken ct = default);

    /// <summary>Publishes that a provider history fetch finished, only to the connections of <paramref name="requestedByMemberId"/>.</summary>
    Task PublishConversationHistoryFetchFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid commandId,
        ConversationHistoryFetchOutcome outcome,
        CancellationToken ct);

    /// <summary>Publishes the full tag catalog (including archived tags) to every omnichannel reader.</summary>
    Task PublishTagsChangedAsync(OrganizationId organizationId, IReadOnlyList<TagRecord> tags, CancellationToken ct = default);

    /// <summary>Publishes a conversation after its tag set changed, carrying <paramref name="tagIds"/> and honouring per-connection visibility.</summary>
    Task PublishConversationTagsChangedAsync(
        OrganizationId organizationId,
        ConversationSummary conversation,
        IReadOnlyList<Guid> tagIds,
        CancellationToken ct = default);

    /// <summary>Publishes a quick-reply change: organization scope to every reader, personal scope only to <paramref name="ownerMemberId"/>.</summary>
    Task PublishQuickRepliesChangedAsync(
        OrganizationId organizationId,
        QuickReplyScope scope,
        MemberId? ownerMemberId,
        CancellationToken ct = default);

    /// <summary>
    /// Publishes a changed contact (name or phone) and, for each of its conversations, the conversation honouring per-connection visibility. The phone is personal data and only reaches
    /// connections allowed to see at least one of the contact's conversations.
    /// </summary>
    Task PublishChannelContactChangedAsync(
        OrganizationId organizationId,
        ContactProfile contact,
        IReadOnlyList<ConversationSummary> conversations,
        CancellationToken ct = default);
}
