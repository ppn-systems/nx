// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Contracts.Omnichannel.Operations.S2C;
using Nx.Contracts.Omnichannel.FriendRequests.S2C;
using Nx.Contracts.Omnichannel.Polls.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Mapping;

namespace Nx.Handlers.Realtime.Notifiers;

internal sealed class ConversationRealtimeNotifier : IConversationRealtimeNotifier
{
    private readonly ConversationAudienceFanOut _fanOut;
    private readonly RealtimeFailureLog _failures;

    public ConversationRealtimeNotifier(ConversationAudienceFanOut fanOut, RealtimeFailureLog failures)
    {
        ArgumentNullException.ThrowIfNull(fanOut);
        ArgumentNullException.ThrowIfNull(failures);
        _fanOut = fanOut;
        _failures = failures;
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

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via SyncConversation, the change moved the message's cursor.")]
    public async Task PublishChannelPollChangedAsync(
        OrganizationId organizationId,
        ChannelMessageRecord message,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        try
        {
            Audience audience = await _fanOut.ResolveAudienceAsync(organizationId, message.ConversationId, ct).ConfigureAwait(false);
            using PacketScope<ChannelPollChangedEvent> lease = PacketFactory<ChannelPollChangedEvent>.Acquire();
            lease.Value.ConversationId = message.ConversationId;
            lease.Value.MessageId = message.Id;
            lease.Value.Poll = ConversationWireMapper.ToPollWire(message.Poll);
            await _fanOut.FanOutAsync(organizationId, audience, lease.Value, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.ChannelPollChanged, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via SyncConversation, the change moved the message's cursor.")]
    public async Task PublishChannelFriendInviteChangedAsync(
        OrganizationId organizationId,
        ChannelMessageRecord message,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        try
        {
            Audience audience = await _fanOut.ResolveAudienceAsync(organizationId, message.ConversationId, ct).ConfigureAwait(false);
            using PacketScope<ChannelFriendInviteChangedEvent> lease = PacketFactory<ChannelFriendInviteChangedEvent>.Acquire();
            lease.Value.ConversationId = message.ConversationId;
            lease.Value.MessageId = message.Id;
            lease.Value.Invite = ConversationWireMapper.ToInviteWire(message.FriendInvite);
            await _fanOut.FanOutAsync(organizationId, audience, lease.Value, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.ChannelFriendInviteChanged, organizationId, ex);
        }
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

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via SyncConversations.")]
    public async Task<bool> PublishConversationRemovedAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> replacedAssigneeMemberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(replacedAssigneeMemberIds);

        try
        {
            using PacketScope<ConversationRemovedEvent> lease = PacketFactory<ConversationRemovedEvent>.Acquire();
            lease.Value.ConversationId = conversationId;
            return await _fanOut
                .SendRemovedAsync(organizationId, conversationId, replacedAssigneeMemberIds, lease.Value, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.ConversationRemoved, organizationId, ex);
            return false;
        }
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
            lease.Value.Message = ConversationWireMapper.ToWire(message);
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
            lease.Value.Conversation = ConversationWireMapper.ToGroupEventWire(conversation);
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
            Nx.Contracts.Omnichannel.Conversations.ConversationWire wire = ConversationWireMapper.ToGroupEventWire(conversation);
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
        Justification = "Best-effort omnichannel live signal push.")]
    public async Task PublishChannelLiveSignalAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        Guid conversationId,
        ChannelLiveSignalKind kind,
        string summaryCode,
        long occurredAtUnixMs,
        CancellationToken ct = default)
    {
        try
        {
            Audience audience = await _fanOut.ResolveAudienceAsync(organizationId, conversationId, ct).ConfigureAwait(false);
            using PacketScope<ChannelLiveSignalEvent> lease = PacketFactory<ChannelLiveSignalEvent>.Acquire();
            lease.Value.Kind = kind;
            lease.Value.ChannelAccountId = channelAccountId;
            lease.Value.ConversationId = conversationId;
            lease.Value.SummaryCode = summaryCode ?? string.Empty;
            lease.Value.OccurredAtUnixMs = occurredAtUnixMs;
            await _fanOut.FanOutAsync(organizationId, audience, lease.Value, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            _failures.Report(RealtimeOperation.ChannelLiveSignal, organizationId, ex);
        }
    }
}
