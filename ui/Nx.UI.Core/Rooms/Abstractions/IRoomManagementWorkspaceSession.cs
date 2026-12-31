// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.UI.Core.Rooms.Abstractions;

/// <summary>
/// Keyset cursor for message-search paging: the next page holds only hits strictly older than this row.
/// </summary>
/// <param name="CreatedAtUtc">Creation time of the last hit of the previous page.</param>
/// <param name="MessageId">Identifier of the last hit of the previous page.</param>
public readonly record struct MessageSearchCursor(DateTimeOffset CreatedAtUtc, Guid MessageId);

/// <summary>
/// Segregated workspace session port for group/DM management, preferences, search, board items, mutual groups, and S3 attachments.
/// </summary>
public interface IRoomManagementWorkspaceSession :
    IObjectStorageWorkspaceSession,
    IRoomBoardWorkspaceSession,
    IRoomPreferenceWorkspaceSession
{
    /// <summary>Adds organization members to a channel or group.</summary>
    Task<OpStatus> AddRoomMembersAsync(Guid roomId, IReadOnlyList<Guid> memberIds, CancellationToken ct = default);

    /// <summary>Removes a member from a channel or group.</summary>
    Task<OpStatus> RemoveRoomMemberAsync(Guid roomId, Guid targetMemberId, CancellationToken ct = default);

    /// <summary>Promotes or demotes a room member's role.</summary>
    Task<OpStatus> SetRoomMemberRoleAsync(Guid roomId, Guid targetMemberId, RoomMemberRole role, CancellationToken ct = default);

    /// <summary>Updates a group or channel's name, topic, and S3 avatar object identifier.</summary>
    Task<OpStatus> UpdateRoomProfileAsync(
        Guid roomId,
        string name,
        string topic,
        Guid avatarObjectId,
        CancellationToken ct = default);

    /// <summary>Uploads a group/channel avatar image to S3-compatible storage and returns its committed object ID.</summary>
    Task<(OpStatus Status, Guid ObjectId)> UploadRoomAvatarAsync(
        Guid roomId,
        PickedMediaFile file,
        CancellationToken ct = default);

    /// <summary>Updates group member permissions, admin highlight, history visibility, and disappearing interval.</summary>
    Task<OpStatus> UpdateRoomManagementAsync(
        Guid roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default);

    /// <summary>Turns the room's "block sharing" deterrence flag on or off.</summary>
    Task<OpStatus> SetRoomSharingBlockedAsync(Guid roomId, bool isBlocked, CancellationToken ct = default);

    /// <summary>Deletes/archives a group or channel.</summary>
    Task<OpStatus> DeleteRoomAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>
    /// Hides one message for the caller only (server-side), then drops it from the local store; omnichannel rooms stay local-only.
    /// </summary>
    Task<OpStatus> HideMessageForMeAsync(Guid roomId, Guid messageId, CancellationToken ct = default);

    /// <summary>Pins or unpins a message in a room.</summary>
    Task<OpStatus> SetMessagePinnedAsync(Guid roomId, Guid messageId, bool isPinned, CancellationToken ct = default);

    /// <summary>
    /// Searches messages inside a room, or every room the caller belongs to when <paramref name="roomId"/> is <see cref="Guid.Empty"/>.
    /// Results are newest first; <paramref name="before"/> continues after the last row of the previous page.
    /// A refusal, a fault and a missing answer are the page's status; only <paramref name="ct"/> throws.
    /// </summary>
    Task<MessageSearchPage> SearchRoomMessagesAsync(
        Guid roomId,
        string query,
        Guid? senderMemberId = null,
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        int limit = 30,
        MessageSearchCursor? before = null,
        CancellationToken ct = default);

    /// <summary>
    /// Loads up to <paramref name="limit"/> messages of an internal room with a room sequence below
    /// <paramref name="beforeRoomSeq"/>. Nothing of it is written to the local store.
    /// </summary>
    Task<RoomHistoryPage> LoadRoomHistoryAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default);

    /// <summary>
    /// Loads up to <paramref name="limit"/> messages of an internal room around <paramref name="messageId"/>, with the
    /// sequence they were read below. Nothing of it is written to the local store.
    /// </summary>
    Task<RoomHistoryPage> LoadRoomHistoryAroundAsync(Guid roomId, Guid messageId, int limit, CancellationToken ct = default);

    /// <summary>Lists mutual groups shared with <paramref name="peerMemberId"/>.</summary>
    Task<IReadOnlyList<ConversationRoomItem>> LoadMutualGroupsAsync(Guid peerMemberId, CancellationToken ct = default);

    /// <summary>
    /// Sends an attachment again under the client message id it already has. Nothing is refused on the device: the
    /// server may hold the message and answers a stored send as stored.
    /// </summary>
    Task<ChatMessageItem> RepeatAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default);

    /// <summary>Uploads an image or file attachment to S3-compatible storage and sends a message referencing it.</summary>
    Task<ChatMessageItem> SendAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default);

    /// <summary>
    /// Forwards an already stored attachment into <paramref name="roomId"/> without uploading: the server clones the stored object into
    /// the destination room and the clone id equals <paramref name="clientMessageId"/>.
    /// </summary>
    Task<ChatMessageItem> ForwardAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        ChatAttachmentPreview attachment,
        string captionBody,
        CancellationToken ct = default);
}
