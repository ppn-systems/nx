// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Tags;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

/// <summary>
/// Thin facade over the realtime collaborators; keeps the single composition-root type and its public constructor.
/// </summary>
internal sealed class RealtimePublisher : IRealtimePublisher, IOmnichannelRealtimeNotifier, IAsyncDisposable
{
    private readonly ConnectionGroupMembership _membership;
    private readonly ChatRealtimeNotifier _chat;
    private readonly SessionRealtimeControl _sessions;
    private readonly OmnichannelRealtimeNotifier _omnichannel;

    public RealtimePublisher(
        IConnectionHub hub,
        IConnectionBroadcaster broadcaster,
        IConnectionGroupRegistry groups,
        ConnectionRegistry registry,
        IAudienceResolver? audienceResolver = null)
        : this(RealtimeCollaborators.Create(hub, broadcaster, groups, registry, audienceResolver))
    {
    }

    internal RealtimePublisher(RealtimeCollaborators collaborators)
    {
        ArgumentNullException.ThrowIfNull(collaborators);
        _membership = collaborators.Membership;
        _chat = collaborators.Chat;
        _sessions = collaborators.Sessions;
        _omnichannel = collaborators.Omnichannel;
    }

    public Task JoinAuthenticatedGroupsAsync(
        ulong connectionKey,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
        => _membership.JoinAuthenticatedGroupsAsync(connectionKey, organizationId, memberId, ct);

    public Task JoinRoomGroupsAsync(
        ulong connectionKey,
        OrganizationId organizationId,
        IReadOnlyList<RoomId> roomIds,
        CancellationToken ct = default)
        => _membership.JoinRoomGroupsAsync(connectionKey, organizationId, roomIds, ct);

    public Task AddMemberToRoomGroupAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct = default)
        => _membership.AddMemberToRoomGroupAsync(organizationId, memberId, roomId, ct);

    public Task RemoveMemberFromRoomGroupAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct = default)
        => _membership.RemoveMemberFromRoomGroupAsync(organizationId, memberId, roomId, ct);

    public Task PublishRoomMessageCreatedAsync(
        OrganizationId organizationId,
        MessageRecord message,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default)
        => _chat.PublishRoomMessageCreatedAsync(organizationId, message, excludeConnectionKey, ct);

    public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        => _chat.PublishRoomMessageChangedAsync(organizationId, message, kind, excludeConnectionKey, ct);

    public Task PublishRoomListChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        RoomListChangeKind changeKind,
        long lastReadSeq = 0,
        int mentionCount = 0,
        int metadataVersion = 0,
        CancellationToken ct = default)
        => _chat.PublishRoomListChangedAsync(organizationId, memberId, roomId, changeKind, lastReadSeq, mentionCount, metadataVersion, ct);

    public Task PublishConversationLabelsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<ConversationLabelRecord> labels,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default)
        => _chat.PublishConversationLabelsChangedAsync(organizationId, memberId, labels, excludeConnectionKey, ct);

    public Task PublishContactsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        ContactsChangeKind changeKind,
        Guid subjectId,
        CancellationToken ct = default)
        => _chat.PublishContactsChangedAsync(organizationId, memberId, changeKind, subjectId, ct);

    public Task DisconnectDeviceSessionAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId,
        SessionRevokeReason reason,
        CancellationToken ct = default)
        => _sessions.DisconnectDeviceSessionAsync(organizationId, memberId, sessionId, reason, ct);

    public Task DisconnectMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        CancellationToken ct = default)
        => _sessions.DisconnectMemberAsync(organizationId, memberId, reason, ct);

    public Task NotifyMemberPermissionsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet permissions,
        int permissionEpoch,
        CancellationToken ct = default)
        => _sessions.NotifyMemberPermissionsChangedAsync(organizationId, memberId, permissions, permissionEpoch, ct);

    public Task PublishChannelMessageAsync(
        OrganizationId organizationId,
        ChannelMessageRecord message,
        CancellationToken ct = default)
        => _omnichannel.PublishChannelMessageAsync(organizationId, message, ct);

    public Task PublishConversationChangedAsync(
        OrganizationId organizationId,
        ConversationSummary conversation,
        CancellationToken ct = default)
        => _omnichannel.PublishConversationChangedAsync(organizationId, conversation, ct);

    public Task PublishMessageAndConversationAsync(
        OrganizationId organizationId,
        ChannelMessageRecord? message,
        ConversationSummary? conversation,
        CancellationToken ct = default)
        => _omnichannel.PublishMessageAndConversationAsync(organizationId, message, conversation, ct);

    public Task PublishConversationMarkerChangedAsync(
        OrganizationId organizationId,
        Guid conversationId,
        ConversationMarkerState state,
        CancellationToken ct = default)
        => this._omnichannel.PublishConversationMarkerChangedAsync(organizationId, conversationId, state, ct);

    public Task PublishRoutingSettingsChangedAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct = default)
        => _omnichannel.PublishRoutingSettingsChangedAsync(organizationId, channelAccountId, ct);

    public Task PublishAgentAvailabilityChangedAsync(
        OrganizationId organizationId,
        AgentAvailabilityRow agent,
        CancellationToken ct = default)
        => _omnichannel.PublishAgentAvailabilityChangedAsync(organizationId, agent, ct);

    public Task PublishChannelAccountStatusChangedAsync(
        OrganizationId organizationId,
        ChannelAccountRecord account,
        CancellationToken ct = default)
        => _omnichannel.PublishChannelAccountStatusChangedAsync(organizationId, account, ct);

    public Task PublishQrLoginUpdatedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        QrLoginUpdate update,
        CancellationToken ct = default)
        => _omnichannel.PublishQrLoginUpdatedAsync(organizationId, requestedByMemberId, update, ct);

    public Task PublishConversationHistoryFetchFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid commandId,
        ConversationHistoryFetchOutcome outcome,
        CancellationToken ct)
        => _omnichannel.PublishConversationHistoryFetchFinishedAsync(organizationId, requestedByMemberId, commandId, outcome, ct);

    public Task PublishTagsChangedAsync(
        OrganizationId organizationId,
        IReadOnlyList<TagRecord> tags,
        CancellationToken ct = default)
        => _omnichannel.PublishTagsChangedAsync(organizationId, tags, ct);

    public Task PublishConversationTagsChangedAsync(
        OrganizationId organizationId,
        ConversationSummary conversation,
        IReadOnlyList<Guid> tagIds,
        CancellationToken ct = default)
        => _omnichannel.PublishConversationTagsChangedAsync(organizationId, conversation, tagIds, ct);

    public Task PublishChannelContactChangedAsync(
        OrganizationId organizationId,
        ContactProfile contact,
        IReadOnlyList<ConversationSummary> conversations,
        CancellationToken ct = default)
        => _omnichannel.PublishChannelContactChangedAsync(organizationId, contact, conversations, ct);

    public Task PublishQuickRepliesChangedAsync(
        OrganizationId organizationId,
        QuickReplyScope scope,
        MemberId? ownerMemberId,
        CancellationToken ct = default)
        => _omnichannel.PublishQuickRepliesChangedAsync(organizationId, scope, ownerMemberId, ct);

    public ValueTask DisposeAsync() => _chat.DisposeAsync();
}
