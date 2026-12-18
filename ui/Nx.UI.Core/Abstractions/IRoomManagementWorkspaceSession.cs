// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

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

    /// <summary>Deletes/archives a group or channel.</summary>
    Task<OpStatus> DeleteRoomAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Pins or unpins a message in a room.</summary>
    Task<OpStatus> SetMessagePinnedAsync(Guid roomId, Guid messageId, bool isPinned, CancellationToken ct = default);

    /// <summary>Searches messages inside a room.</summary>
    Task<IReadOnlyList<ChatMessageItem>> SearchRoomMessagesAsync(
        Guid roomId,
        string query,
        Guid? senderMemberId = null,
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        CancellationToken ct = default);

    /// <summary>Lists mutual groups shared with <paramref name="peerMemberId"/>.</summary>
    Task<IReadOnlyList<ConversationRoomItem>> LoadMutualGroupsAsync(Guid peerMemberId, CancellationToken ct = default);

    /// <summary>Uploads an image or file attachment to S3-compatible storage and sends a message referencing it.</summary>
    Task<ChatMessageItem> SendAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        CancellationToken ct = default);
}
