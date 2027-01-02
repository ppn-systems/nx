// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Board;
using Nx.Abstractions.Chat.Friends;
using Nx.Abstractions.Chat.Labels;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Application.Tests.Chat;

/// <summary>Test-only forwarding object implementing every narrow chat interface by delegating to the composed collaborators, so tests can call them through one instance.</summary>
internal sealed class ChatTestServices :
    IConnectionRoomBinder,
    IRoomCreationService,
    IRoomMembershipService,
    IRoomMessagingService,
    IRoomSyncService,
    IConversationLabelService,
    IRoomModerationService,
    IRoomPreferenceService,
    IRoomBoardService,
    IFriendshipService,
    IRoomOverseeService,
    IRoomPresenceService,
    IRoomMessageActionService,
    IRoomReactionService
{
    private readonly IConnectionRoomBinder _roomBinder;
    private readonly IRoomCreationService _creation;
    private readonly IRoomMembershipService _membership;
    private readonly IRoomMessagingService _messaging;
    private readonly IRoomSyncService _sync;
    private readonly IConversationLabelService _labels;
    private readonly IRoomModerationService _moderation;
    private readonly IRoomPreferenceService _preferences;
    private readonly IRoomBoardService _board;
    private readonly IFriendshipService _contacts;
    private readonly IRoomOverseeService _oversee;
    private readonly IRoomPresenceService _presence;
    private readonly IRoomMessageActionService _messageActions;
    private readonly IRoomReactionService _reactions;

    /// <summary>Initializes a new <see cref="ChatTestServices"/> from its collaborators.</summary>
    public ChatTestServices(
        IConnectionRoomBinder roomBinder,
        IRoomCreationService creation,
        IRoomMembershipService membership,
        IRoomMessagingService messaging,
        IRoomSyncService sync,
        IConversationLabelService labels,
        IRoomModerationService moderation,
        IRoomPreferenceService preferences,
        IRoomBoardService board,
        IFriendshipService contacts,
        IRoomOverseeService oversee,
        IRoomPresenceService presence,
        IRoomMessageActionService messageActions,
        IRoomReactionService reactions)
    {
        ArgumentNullException.ThrowIfNull(roomBinder);
        ArgumentNullException.ThrowIfNull(creation);
        ArgumentNullException.ThrowIfNull(membership);
        ArgumentNullException.ThrowIfNull(messaging);
        ArgumentNullException.ThrowIfNull(sync);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(moderation);
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(contacts);
        ArgumentNullException.ThrowIfNull(oversee);
        ArgumentNullException.ThrowIfNull(presence);
        ArgumentNullException.ThrowIfNull(messageActions);
        ArgumentNullException.ThrowIfNull(reactions);

        _roomBinder = roomBinder;
        _creation = creation;
        _membership = membership;
        _messaging = messaging;
        _sync = sync;
        _labels = labels;
        _moderation = moderation;
        _preferences = preferences;
        _board = board;
        _contacts = contacts;
        _oversee = oversee;
        _presence = presence;
        _messageActions = messageActions;
        _reactions = reactions;
    }

    /// <inheritdoc />
    public Task BindConnectionRoomsAsync(RequestContext context, CancellationToken ct = default)
        => _roomBinder.BindConnectionRoomsAsync(context, ct);

    /// <inheritdoc />
    public Task<OpenRoomResult> OpenDirectRoomAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default)
        => _creation.OpenDirectRoomAsync(context, peerMemberId, ct);

    /// <inheritdoc />
    public Task<OpenRoomResult> CreateChannelAsync(
        RequestContext context,
        CreateChannelCommand command,
        CancellationToken ct = default)
        => _creation.CreateChannelAsync(context, command, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<PublicChannelRecord> Channels, bool HasMore)> ListPublicChannelsAsync(
        RequestContext context,
        string nameQuery,
        RoomId afterRoomId,
        int limit,
        CancellationToken ct = default)
        => _membership.ListPublicChannelsAsync(context, nameQuery, afterRoomId, limit, ct);

    /// <inheritdoc />
    public Task<OpStatus> JoinPublicChannelAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
        => _membership.JoinPublicChannelAsync(context, roomId, ct);

    /// <inheritdoc />
    public Task<OpStatus> AddRoomMembersAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
        => _membership.AddRoomMembersAsync(context, roomId, memberIds, ct);

    /// <inheritdoc />
    public Task<OpStatus> LeaveRoomAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
        => _membership.LeaveRoomAsync(context, roomId, ct);

    /// <inheritdoc />
    public Task<SendMessageResult> SendMessageAsync(
        RequestContext context,
        SendMessageCommand command,
        CancellationToken ct = default)
        => _messaging.SendMessageAsync(context, command, ct);

    /// <inheritdoc />
    public Task<OpStatus> MarkRoomReadAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
        => _messaging.MarkRoomReadAsync(context, roomId, upToRoomSeq, ct);

    /// <inheritdoc />
    public Task<SyncRoomsResult> SyncRoomsAsync(RequestContext context, CancellationToken ct = default)
        => _sync.SyncRoomsAsync(context, ct);

    /// <inheritdoc />
    public Task<SyncRoomResult> SyncRoomAsync(
        RequestContext context,
        RoomId roomId,
        long sinceModSeq,
        int limit,
        long lowestHeldSeq = 0,
        CancellationToken ct = default)
        => _sync.SyncRoomAsync(context, roomId, sinceModSeq, limit, lowestHeldSeq, ct);

    /// <inheritdoc />
    public Task<GetRoomHistoryResult> GetRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default)
        => _sync.GetRoomHistoryAsync(context, roomId, beforeRoomSeq, limit, ct);

    public Task<GetRoomHistoryResult> GetRoomHistoryAroundAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        int limit,
        CancellationToken ct = default)
        => _sync.GetRoomHistoryAroundAsync(context, roomId, messageId, limit, ct);

    /// <inheritdoc />
    public Task<SyncConversationLabelsResult> SyncLabelsAsync(
        RequestContext context,
        CancellationToken ct = default)
        => _labels.SyncLabelsAsync(context, ct);

    /// <inheritdoc />
    public Task<UpsertConversationLabelResult> UpsertLabelAsync(
        RequestContext context,
        UpsertConversationLabelCommand command,
        CancellationToken ct = default)
        => _labels.UpsertLabelAsync(context, command, ct);

    /// <inheritdoc />
    public Task<OpStatus> DeleteLabelAsync(
        RequestContext context,
        LabelId labelId,
        CancellationToken ct = default)
        => _labels.DeleteLabelAsync(context, labelId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomLabelsAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<LabelId> labelIds,
        CancellationToken ct = default)
        => _labels.SetRoomLabelsAsync(context, roomId, labelIds, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<RoomMemberSummaryRecord> Members)> ListRoomMembersAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
        => _moderation.ListRoomMembersAsync(context, roomId, ct);

    /// <inheritdoc />
    public Task<OpStatus> RemoveRoomMemberAsync(
        RequestContext context,
        RoomId roomId,
        MemberId targetMemberId,
        CancellationToken ct = default)
        => _moderation.RemoveRoomMemberAsync(context, roomId, targetMemberId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomMemberRoleAsync(
        RequestContext context,
        RoomId roomId,
        MemberId targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default)
        => _moderation.SetRoomMemberRoleAsync(context, roomId, targetMemberId, role, ct);

    /// <inheritdoc />
    public Task<OpStatus> UpdateRoomProfileAsync(
        RequestContext context,
        RoomId roomId,
        string name,
        string topic,
        StorageObjectId? avatarObjectId,
        CancellationToken ct = default)
        => _moderation.UpdateRoomProfileAsync(context, roomId, name, topic, avatarObjectId, ct);

    /// <inheritdoc />
    public Task<OpStatus> UpdateRoomManagementAsync(
        RequestContext context,
        RoomId roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default)
        => _moderation.UpdateRoomManagementAsync(context, roomId, memberPermissions, highlightAdminMessages, allowNewMemberHistory, disappearingSeconds, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomSharingBlockedAsync(
        RequestContext context,
        RoomId roomId,
        bool isBlocked,
        CancellationToken ct = default)
        => _moderation.SetRoomSharingBlockedAsync(context, roomId, isBlocked, ct);

    /// <inheritdoc />
    public Task<OpStatus> ClearHistoryForEveryoneAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
        => _moderation.ClearHistoryForEveryoneAsync(context, roomId, upToRoomSeq, ct);

    /// <inheritdoc />
    public Task<OpStatus> DeleteRoomAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
        => _moderation.DeleteRoomAsync(context, roomId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomPreferenceAsync(
        RequestContext context,
        RoomId roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default)
        => _preferences.SetRoomPreferenceAsync(context, roomId, isPinned, mutedUntilUnixMs, isHidden, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomNotifyLevelAsync(
        RequestContext context,
        RoomId roomId,
        NotifyLevel level,
        CancellationToken ct = default)
        => _preferences.SetRoomNotifyLevelAsync(context, roomId, level, ct);

    /// <inheritdoc />
    public Task<OpStatus> ClearRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
        => _preferences.ClearRoomHistoryAsync(context, roomId, upToRoomSeq, ct);

    /// <inheritdoc />
    public Task<OpStatus> HideMessageForMeAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        CancellationToken ct = default)
        => _preferences.HideMessageForMeAsync(context, roomId, messageId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetMessagePinnedAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        bool isPinned,
        CancellationToken ct = default)
        => _preferences.SetMessagePinnedAsync(context, roomId, messageId, isPinned, ct);

    /// <inheritdoc />
    public Task<OpStatus> EditMessageAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        string body,
        CancellationToken ct = default)
        => _messageActions.EditMessageAsync(context, roomId, messageId, body, ct);

    /// <inheritdoc />
    public Task<OpStatus> RecallMessageAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        CancellationToken ct = default)
        => _messageActions.RecallMessageAsync(context, roomId, messageId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetReactionAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        string emoji,
        CancellationToken ct = default)
        => _reactions.SetReactionAsync(context, roomId, messageId, emoji, ct);

    /// <inheritdoc />
    public Task<OpStatus> RemoveReactionAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        CancellationToken ct = default)
        => _reactions.RemoveReactionAsync(context, roomId, messageId, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<MessageRecord> Messages)> SearchRoomMessagesAsync(
        RequestContext context,
        RoomId roomId,
        string query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        SearchCursor? before = null,
        CancellationToken ct = default)
        => _preferences.SearchRoomMessagesAsync(context, roomId, query, senderMemberId, fromUtc, toUtc, limit, before, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<RoomSummaryRecord> Rooms)> ListMutualGroupsAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default)
        => _preferences.ListMutualGroupsAsync(context, peerMemberId, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<RoomBoardItemRecord> Items)> ListRoomBoardItemsAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
        => _board.ListRoomBoardItemsAsync(context, roomId, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, RoomBoardItemRecord? Item)> UpsertRoomBoardItemAsync(
        RequestContext context,
        BoardItemId? itemId,
        RoomId roomId,
        RoomBoardItemKind kind,
        string title,
        string content,
        DateTimeOffset? dueAtUtc,
        bool isPinned,
        CancellationToken ct = default)
        => _board.UpsertRoomBoardItemAsync(context, itemId, roomId, kind, title, content, dueAtUtc, isPinned, ct);

    /// <inheritdoc />
    public Task<OpStatus> DeleteRoomBoardItemAsync(
        RequestContext context,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default)
        => _board.DeleteRoomBoardItemAsync(context, roomId, itemId, ct);

    /// <inheritdoc />
    public Task<SyncFriendsResult> SyncFriendsAsync(RequestContext context, CancellationToken ct = default)
        => _contacts.SyncFriendsAsync(context, ct);

    /// <inheritdoc />
    public Task<SendFriendRequestResult> SendFriendRequestAsync(
        RequestContext context,
        MemberId targetMemberId,
        string greeting,
        string source,
        CancellationToken ct = default)
        => _contacts.SendFriendRequestAsync(context, targetMemberId, greeting, source, ct);

    /// <inheritdoc />
    public Task<OpStatus> RespondFriendRequestAsync(
        RequestContext context,
        FriendRequestId requestId,
        bool accept,
        CancellationToken ct = default)
        => _contacts.RespondFriendRequestAsync(context, requestId, accept, ct);

    /// <inheritdoc />
    public Task<OpStatus> CancelFriendRequestAsync(
        RequestContext context,
        FriendRequestId requestId,
        CancellationToken ct = default)
        => _contacts.CancelFriendRequestAsync(context, requestId, ct);

    /// <inheritdoc />
    public Task<OpStatus> RemoveFriendAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default)
        => _contacts.RemoveFriendAsync(context, peerMemberId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SendRoomInvitationAsync(
        RequestContext context,
        RoomId roomId,
        MemberId inviteeMemberId,
        CancellationToken ct = default)
        => _contacts.SendRoomInvitationAsync(context, roomId, inviteeMemberId, ct);

    /// <inheritdoc />
    public Task<OpStatus> RespondRoomInvitationAsync(
        RequestContext context,
        RoomInvitationId invitationId,
        bool accept,
        CancellationToken ct = default)
        => _contacts.RespondRoomInvitationAsync(context, invitationId, accept, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetStrangerMessagingPrivacyAsync(
        RequestContext context,
        bool allowStrangerMessages,
        CancellationToken ct = default)
        => _contacts.SetStrangerMessagingPrivacyAsync(context, allowStrangerMessages, ct);

    /// <inheritdoc />
    public Task<OverseeRoomsResult> ListOverseeRoomsAsync(
        RequestContext context,
        RoomId afterRoomId,
        int limit,
        CancellationToken ct = default)
        => _oversee.ListOverseeRoomsAsync(context, afterRoomId, limit, ct);

    /// <inheritdoc />
    public Task<OverseeHistoryResult> ReadOverseeRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default)
        => _oversee.ReadOverseeRoomHistoryAsync(context, roomId, beforeRoomSeq, limit, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetTypingAsync(
        RequestContext context,
        RoomId roomId,
        bool isTyping,
        ulong? sourceConnectionKey,
        CancellationToken ct = default)
        => _presence.SetTypingAsync(context, roomId, isTyping, sourceConnectionKey, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, RoomReadStates States)> GetRoomReadStatesAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
        => _presence.GetRoomReadStatesAsync(context, roomId, ct);
}
