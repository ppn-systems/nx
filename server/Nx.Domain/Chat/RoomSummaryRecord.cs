// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>
/// Authoritative room summary returned by <c>SyncRooms</c>.
/// </summary>
public sealed record RoomSummaryRecord
{
    /// <summary>Room identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Room kind.</summary>
    public required RoomKind Kind { get; init; }

    /// <summary>Channel name, or empty for direct rooms.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Channel topic, or empty when unset.</summary>
    public string Topic { get; init; } = string.Empty;

    /// <summary>Peer member identifier for direct rooms, or <see langword="null"/> for channels.</summary>
    public MemberId? PeerMemberId { get; init; }

    /// <summary>Current room head sequence.</summary>
    public long LastSeq { get; init; }

    /// <summary>Room metadata version.</summary>
    public int MetadataVersion { get; init; }

    /// <summary>Current member count.</summary>
    public int MemberCount { get; init; }

    /// <summary>Caller's role in the room.</summary>
    public RoomMemberRole MyRole { get; init; }

    /// <summary>Caller's highest read sequence.</summary>
    public long LastReadSeq { get; init; }

    /// <summary>Direct <c>@user</c> mention count since <see cref="LastReadSeq"/>.</summary>
    public int MentionCount { get; init; }

    /// <summary>Capped unread message count (<c>0..100</c>).</summary>
    public int UnreadCountCapped { get; init; }

    /// <summary>Capped <c>@all</c> mention count since <see cref="LastReadSeq"/> (<c>0..100</c>).</summary>
    public int AllMentionCountCapped { get; init; }

    /// <summary>S3-backed group/channel avatar object identifier.</summary>
    public StorageObjectId? AvatarObjectId { get; init; }

    /// <summary>Whether the caller pinned this conversation to the top.</summary>
    public bool IsPinned { get; init; }

    /// <summary>UTC Unix milliseconds until muted, <c>-1</c> for indefinitely, or <c>0</c> when unmuted.</summary>
    public long MutedUntilUnixMs { get; init; }

    /// <summary>Whether the caller hid this conversation.</summary>
    public bool IsHidden { get; init; }

    /// <summary>Configurable member permission flags.</summary>
    public RoomMemberPermissions MemberPermissions { get; init; } = RoomMemberPermissions.All;

    /// <summary>Whether messages from room owner/moderators are highlighted.</summary>
    public bool HighlightAdminMessages { get; init; } = true;

    /// <summary>Whether newly joined members can view prior room history.</summary>
    public bool AllowNewMemberHistory { get; init; } = true;

    /// <summary>Disappearing message lifetime in seconds (<c>0</c> = disabled).</summary>
    public int DisappearingSeconds { get; init; }

    /// <summary>Latest pinned message identifier, if any.</summary>
    public MessageId? PinnedMessageId { get; init; }

    /// <summary>Preview snippet of the latest pinned message.</summary>
    public string PinnedMessagePreview { get; init; } = string.Empty;

    /// <summary>Organization unit kind when this is the managed room of a class, campus or team; otherwise <see cref="OrganizationUnitKind.None"/>.</summary>
    public OrganizationUnitKind ManagedUnitKind { get; init; }

    /// <summary>The caller's stored notification level for the room.</summary>
    public NotifyLevel NotifyLevel { get; init; } = NotifyLevel.Default;

    /// <summary>Whether the room's "block sharing" deterrence flag is on.</summary>
    public bool IsSharingBlocked { get; init; }

    /// <summary>Sequence of the newest message the caller may see, or <c>0</c> when there is none.</summary>
    public long LastMessageSeq { get; init; }

    /// <summary>Sender of that message, or <see langword="null"/>.</summary>
    public MemberId? LastMessageSenderId { get; init; }

    /// <summary>Whether that sender's personal data was erased.</summary>
    public bool IsLastMessageSenderErased { get; init; }

    /// <summary>Its text, empty when it has none or was recalled. The store may already have shortened a long one.</summary>
    public string LastMessagePreview { get; init; } = string.Empty;

    /// <summary>Its attachment, or <see cref="LastMessageAttachmentKind.None"/> when it has none or was recalled.</summary>
    public LastMessageAttachmentKind LastMessageAttachment { get; init; }

    /// <summary>Whether that message was recalled.</summary>
    public bool IsLastMessageRecalled { get; init; }

    /// <summary>Time of that message; without one, the time the caller joined the room.</summary>
    public DateTimeOffset LastActivityAt { get; init; } = DateTimeOffset.UnixEpoch;

    /// <summary>When that message disappears; <see langword="null"/> when it never does or there is none.</summary>
    public DateTimeOffset? LastMessageExpiresAt { get; init; }

    /// <summary>Whether an administrator closed the room.</summary>
    public bool IsClosed { get; init; }
}
