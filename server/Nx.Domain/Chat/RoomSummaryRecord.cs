// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
}
