// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat.Rooms;

/// <summary>
/// Immutable client-side snapshot of a chat room summary from <c>SyncRooms</c>.
/// </summary>
public sealed record ChatRoomSummarySnapshot(
    Guid RoomId,
    RoomKind Kind,
    string Name,
    string Topic,
    Guid PeerMemberId,
    long LastSeq,
    int MemberCount,
    RoomMemberRole MyRole,
    long LastReadSeq,
    int MentionCount,
    int UnreadCountCapped,
    int AllMentionCountCapped,
    Guid AvatarObjectId = default,
    bool IsPinned = false,
    long MutedUntilUnixMs = 0,
    bool IsHidden = false,
    RoomMemberPermissions MemberPermissions = RoomMemberPermissions.All,
    bool HighlightAdminMessages = true,
    bool AllowNewMemberHistory = true,
    int DisappearingSeconds = 0,
    Guid PinnedMessageId = default,
    string PinnedMessagePreview = "",
    OrganizationUnitKind ManagedUnitKind = OrganizationUnitKind.None,
    NotifyLevel NotifyLevel = NotifyLevel.Default,
    bool IsSharingBlocked = false,
    long LastMessageSeq = 0,
    Guid LastMessageSenderId = default,
    bool IsLastMessageSenderErased = false,
    string LastMessagePreview = "",
    LastMessageAttachmentKind LastMessageAttachment = LastMessageAttachmentKind.None,
    bool IsLastMessageRecalled = false,
    long LastActivityAtUnixMs = 0,
    long LastMessageExpiresAtUnixMs = 0,
    bool IsClosed = false);
