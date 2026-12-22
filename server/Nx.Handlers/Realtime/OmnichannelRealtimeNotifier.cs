// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Nx.Contracts.Omnichannel.Contacts.S2C;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Linking.S2C;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.QuickReplies.S2C;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Contracts.Omnichannel.Tags.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Omnichannel.Tags;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed class OmnichannelRealtimeNotifier : IOmnichannelRealtimeNotifier
{
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly ConnectionRegistry _registry;
    private readonly ConversationAudienceFanOut _fanOut;
    private readonly RealtimeFailureLog _failures;

    public OmnichannelRealtimeNotifier(
        IConnectionBroadcaster broadcaster,
        IConnectionGroupRegistry groups,
        ConnectionRegistry registry,
        ConversationAudienceFanOut fanOut,
        RealtimeFailureLog? failures = null)
    {
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(fanOut);
        _broadcaster = broadcaster;
        _groups = groups;
        _registry = registry;
        _fanOut = fanOut;
        _failures = failures ?? RealtimeFailureLog.Disabled;
    }

    public async Task PublishChannelMessageAsync(
        OrganizationId organizationId,
        ChannelMessageRecord message,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        Audience audience;
        try
        {
            audience = await _fanOut.ResolveAudienceAsync(organizationId, message.ConversationId, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            // Best effort: a cancelled push is dropped, never thrown to the caller.
            _failures.Report(RealtimeOperation.ChannelMessage, organizationId, ex);
            return;
        }

        await this.SendMessageAsync(organizationId, audience, message, ct).ConfigureAwait(false);
    }

    public async Task PublishConversationChangedAsync(
        OrganizationId organizationId,
        ConversationSummary conversation,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);

        Audience audience;
        try
        {
            audience = await _fanOut.ResolveAudienceAsync(organizationId, conversation.Conversation.Id, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            _failures.Report(RealtimeOperation.ConversationChanged, organizationId, ex);
            return;
        }

        await this.SendConversationAsync(organizationId, audience, conversation, ct).ConfigureAwait(false);
    }

    public async Task PublishMessageAndConversationAsync(
        OrganizationId organizationId,
        ChannelMessageRecord? message,
        ConversationSummary? conversation,
        CancellationToken ct = default)
    {
        if (message is null && conversation is null)
        {
            return;
        }

        Audience audience;
        try
        {
            // The summary carries account and assignees, so the conversation is not read again.
            audience = conversation is not null
                ? (await _fanOut.ResolveAudiencesAsync(organizationId, [conversation.Conversation], ct).ConfigureAwait(false))[0]
                : await _fanOut.ResolveAudienceAsync(organizationId, message!.ConversationId, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            _failures.Report(RealtimeOperation.ChannelMessage, organizationId, ex);
            return;
        }

        if (message is not null)
        {
            await this.SendMessageAsync(organizationId, audience, message, ct).ConfigureAwait(false);
        }

        if (conversation is not null)
        {
            await this.SendConversationAsync(organizationId, audience, conversation, ct).ConfigureAwait(false);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via SyncConversations/SyncConversation.")]
    private async Task SendMessageAsync(OrganizationId organizationId, Audience audience, ChannelMessageRecord message, CancellationToken ct)
    {
        try
        {
            using PacketScope<ChannelMessageEvent> lease = PacketFactory<ChannelMessageEvent>.Acquire();
            lease.Value.Message = OmnichannelWireMapper.ToWire(message);
            await _fanOut.FanOutAsync(organizationId, audience, lease.Value, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.ChannelMessage, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via SyncConversations.")]
    private async Task SendConversationAsync(OrganizationId organizationId, Audience audience, ConversationSummary conversation, CancellationToken ct)
    {
        try
        {
            using PacketScope<ConversationChangedEvent> lease = PacketFactory<ConversationChangedEvent>.Acquire();
            lease.Value.Conversation = OmnichannelWireMapper.ToGroupEventWire(conversation);
            await _fanOut.FanOutAsync(organizationId, audience, lease.Value, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.ConversationChanged, organizationId, ex);
        }
    }

    public async Task PublishConversationMarkerChangedAsync(
        OrganizationId organizationId,
        Guid conversationId,
        ConversationMarkerState state,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        try
        {
            Audience audience = await _fanOut.ResolveAudienceAsync(organizationId, conversationId, ct).ConfigureAwait(false);
            using PacketScope<ConversationMarkerChangedEvent> lease = PacketFactory<ConversationMarkerChangedEvent>.Acquire();
            lease.Value.ConversationId = conversationId;
            lease.Value.Pinned = state.Pinned;
            lease.Value.MutedUntilUnixMs = state.MutedUntilUnixMs;
            lease.Value.ManualUnread = state.ManualUnread;
            await _fanOut.FanOutAsync(organizationId, audience, lease.Value, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            _failures.Report(RealtimeOperation.ConversationMarkerChanged, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via GetRoutingSettings.")]
    public async Task PublishRoutingSettingsChangedAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct = default)
    {
        try
        {
            using PacketScope<RoutingSettingsChangedEvent> lease = PacketFactory<RoutingSettingsChangedEvent>.Acquire();
            lease.Value.ChannelAccountId = channelAccountId;
            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.Omnichannel(organizationId), lease.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.RoutingSettingsChanged, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via ListAgentAvailability.")]
    public async Task PublishAgentAvailabilityChangedAsync(
        OrganizationId organizationId,
        AgentAvailabilityRow agent,
        CancellationToken ct = default)
    {
        try
        {
            using PacketScope<AgentAvailabilityChangedEvent> lease = PacketFactory<AgentAvailabilityChangedEvent>.Acquire();
            lease.Value.Agent = OmnichannelWireMapper.ToWire(agent);
            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.Omnichannel(organizationId), lease.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.AgentAvailabilityChanged, organizationId, ex);
        }
    }

    /// <summary>
    /// Publishes a channel account change. Every omnichannel reader receives the account with the state reason and
    /// last connection time cleared; connections that also hold channel account management receive a second event with
    /// the full account. Both events carry the same state, so managers get the redacted event first and the full one second.
    /// The full account is never sent to the reader group.
    /// </summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via ListChannelAccounts.")]
    public async Task PublishChannelAccountStatusChangedAsync(
        OrganizationId organizationId,
        ChannelAccountRecord account,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        try
        {
            using (PacketScope<ChannelAccountStatusChangedEvent> redacted = PacketFactory<ChannelAccountStatusChangedEvent>.Acquire())
            {
                redacted.Value.Account = OmnichannelWireMapper.ToWire(account with { StateReason = string.Empty, LastConnectedAt = null });
                await _broadcaster
                    .MulticastAsync(_groups, RealtimeGroupNames.Omnichannel(organizationId), redacted.Value, true, ct)
                    .ConfigureAwait(false);
            }

            using PacketScope<ChannelAccountStatusChangedEvent> full = PacketFactory<ChannelAccountStatusChangedEvent>.Acquire();
            full.Value.Account = OmnichannelWireMapper.ToWire(account);
            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.OmnichannelAccountManager(organizationId), full.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.ChannelAccountStatusChanged, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort QR progress push; the requester can restart the login.")]
    public async Task PublishQrLoginUpdatedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        QrLoginUpdate update,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        // QR images are credentials-in-waiting: deliver only to the requesting member's own connections.
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, requestedByMemberId);
        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed)
            {
                continue;
            }

            try
            {
                using PacketScope<QrLoginUpdatedEvent> lease = PacketFactory<QrLoginUpdatedEvent>.Acquire();
                QrLoginUpdatedEvent packet = lease.Value;
                packet.LoginId = update.LoginId;
                packet.Status = update.Progress;
                packet.QrImagePngBase64 = update.QrImagePngBase64 ?? string.Empty;
                packet.ExpiresAtUnixMs = update.ExpiresAtUnixMs;
                packet.ChannelAccountId = update.ChannelAccountId;
                packet.DisplayName = update.DisplayName ?? string.Empty;
                await connection.SendAsync(packet, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failures.Report(RealtimeOperation.QrLoginUpdated, organizationId, ex);
            }
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort history-fetch push; the requester can ask again.")]
    public async Task PublishConversationHistoryFetchFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid commandId,
        ConversationHistoryFetchOutcome outcome,
        CancellationToken ct)
    {
        // Only the requester's own connections: the event reports the result of that member's scroll request.
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, requestedByMemberId);
        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed)
            {
                continue;
            }

            try
            {
                using PacketScope<ConversationHistoryFetchFinishedEvent> lease = PacketFactory<ConversationHistoryFetchFinishedEvent>.Acquire();
                ConversationHistoryFetchFinishedEvent packet = lease.Value;
                packet.CommandId = commandId;
                packet.Outcome = outcome;
                await connection.SendAsync(packet, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failures.Report(RealtimeOperation.ConversationHistoryFetchFinished, organizationId, ex);
            }
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via ListTags.")]
    public async Task PublishTagsChangedAsync(
        OrganizationId organizationId,
        IReadOnlyList<TagRecord> tags,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tags);

        try
        {
            using PacketScope<TagsChangedEvent> lease = PacketFactory<TagsChangedEvent>.Acquire();
            lease.Value.Tags = OmnichannelWireMapper.ToWire(tags);
            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.Omnichannel(organizationId), lease.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.TagsChanged, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via SyncConversations.")]
    public async Task PublishConversationTagsChangedAsync(
        OrganizationId organizationId,
        ConversationSummary conversation,
        IReadOnlyList<Guid> tagIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(tagIds);

        try
        {
            Audience audience = await _fanOut.ResolveAudienceAsync(organizationId, conversation.Conversation.Id, ct).ConfigureAwait(false);
            using PacketScope<ConversationChangedEvent> lease = PacketFactory<ConversationChangedEvent>.Acquire();
            Nx.Contracts.Omnichannel.Conversations.ConversationWire wire = OmnichannelWireMapper.ToGroupEventWire(conversation);
            Guid[] ids = new Guid[tagIds.Count];
            for (int i = 0; i < ids.Length; i++)
            {
                ids[i] = tagIds[i];
            }

            wire.TagIds = ids;
            lease.Value.Conversation = wire;
            await _fanOut.FanOutAsync(organizationId, audience, lease.Value, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.ConversationTagsChanged, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via GetContact and SyncConversations.")]
    public async Task PublishChannelContactChangedAsync(
        OrganizationId organizationId,
        ContactProfile contact,
        IReadOnlyList<ConversationSummary> conversations,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contact);
        ArgumentNullException.ThrowIfNull(conversations);

        try
        {
            using PacketScope<ContactChangedEvent> contactLease = PacketFactory<ContactChangedEvent>.Acquire();
            contactLease.Value.Contact = OmnichannelWireMapper.ToWire(contact);
            if (conversations.Count == 0)
            {
                // No conversation grants visibility: only managers receive the contact.
                await _fanOut.FanOutAsync(organizationId, new Audience(VisibilityMode.AssignedOnly, []), contactLease.Value, ct).ConfigureAwait(false);
            }

            ConversationRecord[] records = new ConversationRecord[conversations.Count];
            for (int i = 0; i < records.Length; i++)
            {
                records[i] = conversations[i].Conversation;
            }

            IReadOnlyList<Audience> audiences = await _fanOut.ResolveAudiencesAsync(organizationId, records, ct).ConfigureAwait(false);
            for (int i = 0; i < conversations.Count; i++)
            {
                Audience audience = audiences[i];
                await _fanOut.FanOutAsync(organizationId, audience, contactLease.Value, ct).ConfigureAwait(false);

                using PacketScope<ConversationChangedEvent> lease = PacketFactory<ConversationChangedEvent>.Acquire();
                lease.Value.Conversation = OmnichannelWireMapper.ToGroupEventWire(conversations[i]);
                await _fanOut.FanOutAsync(organizationId, audience, lease.Value, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.ChannelContactChanged, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via ListQuickReplies.")]
    public async Task PublishQuickRepliesChangedAsync(
        OrganizationId organizationId,
        QuickReplyScope scope,
        MemberId? ownerMemberId,
        CancellationToken ct = default)
    {
        try
        {
            using PacketScope<QuickRepliesChangedEvent> lease = PacketFactory<QuickRepliesChangedEvent>.Acquire();
            lease.Value.Scope = scope;
            if (scope == QuickReplyScope.Organization)
            {
                await _broadcaster
                    .MulticastAsync(_groups, RealtimeGroupNames.Omnichannel(organizationId), lease.Value, true, ct)
                    .ConfigureAwait(false);
                return;
            }

            // Personal quick replies may contain private snippets: only the owner's own connections hear about them.
            if (ownerMemberId is not { } owner)
            {
                return;
            }

            IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, owner);
            for (int i = 0; i < connections.Count; i++)
            {
                if (connections[i].IsDisposed)
                {
                    continue;
                }

                try
                {
                    await connections[i].SendAsync(lease.Value, true, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    _failures.Report(RealtimeOperation.QuickRepliesChanged, organizationId, ex);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.QuickRepliesChanged, organizationId, ex);
        }
    }
}
