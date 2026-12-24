// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

/// <summary>
/// Thin facade over the realtime collaborators; keeps the single composition-root type and its public constructor.
/// </summary>
internal sealed class RealtimePublisher : IRealtimePublisher, IAsyncDisposable
{
    private readonly ConnectionGroupMembership _membership;
    private readonly ChatRealtimeNotifier _chat;
    private readonly SessionRealtimeControl _sessions;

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
    }

    public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId)
        => _membership.WatchMemberRooms(organizationId, memberId);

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

    public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        => _chat.PublishRoomMessageChangedAsync(organizationId, message, hiddenFrom, kind, excludeConnectionKey, ct);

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

    public Task PublishRoomMembersChangedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default)
        => _chat.PublishRoomMembersChangedAsync(organizationId, roomId, excludeConnectionKey, ct);

    public Task PublishRoomHistoryHiddenAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        ulong excludeConnectionKey,
        CancellationToken ct = default)
        => _chat.PublishRoomHistoryHiddenAsync(organizationId, memberId, roomId, excludeConnectionKey, ct);

    public Task PublishPollChangedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        PollRecord poll,
        MessageHiddenMembers hiddenFrom,
        CancellationToken ct = default)
        => _chat.PublishPollChangedAsync(organizationId, roomId, messageId, poll, hiddenFrom, ct);

    public Task PublishOwnPollVoteAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        MessageId messageId,
        PollRecord poll,
        ulong excludeConnectionKey,
        CancellationToken ct = default)
        => _chat.PublishOwnPollVoteAsync(organizationId, memberId, roomId, messageId, poll, excludeConnectionKey, ct);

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

    public Task ReleasePasswordGateAsync(OrganizationId organizationId, MemberId memberId, IConnectionRoomBinder? roomBinder)
        => _sessions.ReleasePasswordGateAsync(organizationId, memberId, roomBinder);

    public Task NotifyMemberPermissionsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet permissions,
        int permissionEpoch,
        CancellationToken ct = default)
        => _sessions.NotifyMemberPermissionsChangedAsync(organizationId, memberId, permissions, permissionEpoch, ct);

    public ValueTask DisposeAsync() => _chat.DisposeAsync();
}
