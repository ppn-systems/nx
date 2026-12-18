// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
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
    Task PublishOmniMessageAsync(OrganizationId organizationId, OmniMessageRecord message, CancellationToken ct = default);

    /// <summary>Publishes a conversation change to the organization's omnichannel group; per-member read fields (last read sequence, unread count) are not meaningful on group events and are sent as zero; clients merge the push without touching their own read state.</summary>
    Task PublishOmniConversationChangedAsync(OrganizationId organizationId, OmniConversationSummary conversation, CancellationToken ct = default);

    /// <summary>Publishes a channel account status change to the organization's omnichannel group.</summary>
    Task PublishChannelAccountStatusChangedAsync(OrganizationId organizationId, ChannelAccountRecord account, CancellationToken ct = default);

    /// <summary>Publishes a routing settings change notice to the organization's omnichannel group (ids only; clients re-read the settings).</summary>
    Task PublishOmniRoutingSettingsChangedAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Publishes an agent availability change to the organization's omnichannel group.</summary>
    Task PublishOmniAgentAvailabilityChangedAsync(OrganizationId organizationId, OmniAgentAvailabilityRow agent, CancellationToken ct = default);

    /// <summary>Publishes a QR login update only to the connections of <paramref name="requestedByMemberId"/>.</summary>
    Task PublishZaloQrLoginUpdatedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        ZaloQrLoginUpdate update,
        CancellationToken ct = default);

    /// <summary>Publishes the full tag catalog (including archived tags) to every omnichannel reader.</summary>
    Task PublishOmniTagsChangedAsync(OrganizationId organizationId, IReadOnlyList<OmniTagRecord> tags, CancellationToken ct = default);

    /// <summary>Publishes a conversation after its tag set changed, carrying <paramref name="tagIds"/> and honouring per-connection visibility.</summary>
    Task PublishOmniConversationTagsChangedAsync(
        OrganizationId organizationId,
        OmniConversationSummary conversation,
        IReadOnlyList<Guid> tagIds,
        CancellationToken ct = default);

    /// <summary>Publishes a quick-reply change: organization scope to every reader, personal scope only to <paramref name="ownerMemberId"/>.</summary>
    Task PublishOmniQuickRepliesChangedAsync(
        OrganizationId organizationId,
        QuickReplyScope scope,
        MemberId? ownerMemberId,
        CancellationToken ct = default);

    /// <summary>
    /// Publishes a changed contact (name or phone) and, for each of its conversations, the conversation with the
    /// inbox-only fields filled in, honouring per-connection visibility. The phone is personal data and only reaches
    /// connections allowed to see at least one of the contact's conversations.
    /// </summary>
    Task PublishOmniContactChangedAsync(
        OrganizationId organizationId,
        OmniContactProfile contact,
        IReadOnlyList<OmniInboxRow> conversations,
        CancellationToken ct = default);
}
