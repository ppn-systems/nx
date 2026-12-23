// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Rooms;

/// <summary>
/// Packable wire summary of a chat room and the caller's unread/mention state.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoomSummaryWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static RoomSummaryWire Create() => new();

    /// <summary>Unique room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Room kind.</summary>
    [SerializeOrder(1)]
    public RoomKind Kind { get; set; } = RoomKind.Direct;

    /// <summary>Channel name, or empty for direct message rooms.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Channel topic, or empty when unset.</summary>
    [SerializeOrder(3)]
    public string Topic { get; set; } = string.Empty;

    /// <summary>Peer member identifier for direct message rooms, or <see cref="Guid.Empty"/> for channels.</summary>
    [SerializeOrder(4)]
    public Guid PeerMemberId { get; set; }

    /// <summary>Current head sequence of the room timeline.</summary>
    [SerializeOrder(5)]
    public long LastSeq { get; set; }

    /// <summary>Current member count in the room.</summary>
    [SerializeOrder(6)]
    public int MemberCount { get; set; }

    /// <summary>Caller's role inside the room.</summary>
    [SerializeOrder(7)]
    public RoomMemberRole MyRole { get; set; } = RoomMemberRole.Member;

    /// <summary>Caller's highest read sequence in the room.</summary>
    [SerializeOrder(8)]
    public long LastReadSeq { get; set; }

    /// <summary>Direct <c>@user</c> mention count since <see cref="LastReadSeq"/>.</summary>
    [SerializeOrder(9)]
    public int MentionCount { get; set; }

    /// <summary>Capped unread message count (<c>0..100</c>, where <c>100</c> displays as <c>99+</c>).</summary>
    [SerializeOrder(10)]
    public int UnreadCountCapped { get; set; }

    /// <summary>Capped <c>@all</c> mention count since <see cref="LastReadSeq"/>.</summary>
    [SerializeOrder(11)]
    public int AllMentionCountCapped { get; set; }

    /// <summary>S3-backed group/channel avatar object identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(12)]
    public Guid AvatarObjectId { get; set; }

    /// <summary>Whether the caller pinned this conversation to the top of their sidebar.</summary>
    [SerializeOrder(13)]
    public bool IsPinned { get; set; }

    /// <summary>UTC Unix milliseconds until notifications are muted, <c>-1</c> for indefinitely, or <c>0</c> if unmuted.</summary>
    [SerializeOrder(14)]
    public long MutedUntilUnixMs { get; set; }

    /// <summary>Whether the caller hid this conversation from the default sidebar.</summary>
    [SerializeOrder(15)]
    public bool IsHidden { get; set; }

    /// <summary>Member capability flags configured for the room.</summary>
    [SerializeOrder(16)]
    public RoomMemberPermissions MemberPermissions { get; set; } = RoomMemberPermissions.All;

    /// <summary>Whether messages from room owner/moderators are visually highlighted.</summary>
    [SerializeOrder(17)]
    public bool HighlightAdminMessages { get; set; } = true;

    /// <summary>Whether newly added members can read prior room history.</summary>
    [SerializeOrder(18)]
    public bool AllowNewMemberHistory { get; set; } = true;

    /// <summary>Disappearing message lifetime in seconds, or <c>0</c> when disabled.</summary>
    [SerializeOrder(19)]
    public int DisappearingSeconds { get; set; }

    /// <summary>Latest pinned message identifier in the room, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(20)]
    public Guid PinnedMessageId { get; set; }

    /// <summary>Preview text of the latest pinned message.</summary>
    [SerializeOrder(21)]
    public string PinnedMessagePreview { get; set; } = string.Empty;

    /// <summary>Organization unit kind when the room is managed from an organization unit, otherwise <see cref="OrganizationUnitKind.None"/>. Server-populated only.</summary>
    [SerializeOrder(22)]
    public OrganizationUnitKind ManagedUnitKind { get; set; } = OrganizationUnitKind.None;

    /// <summary>The caller's stored notification level for the room.</summary>
    [SerializeOrder(23)]
    public NotifyLevel NotifyLevel { get; set; } = NotifyLevel.Default;

    /// <summary>Whether the room's "block sharing" deterrence flag is on (honest-client enforcement only).</summary>
    [SerializeOrder(24)]
    public bool IsSharingBlocked { get; set; }

    /// <summary>Sequence of the newest message the caller may see, or <c>0</c> when there is none.</summary>
    [SerializeOrder(25)]
    public long LastMessageSeq { get; set; }

    /// <summary>Sender of that message, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(26)]
    public Guid LastMessageSenderId { get; set; }

    /// <summary>Whether that sender's personal data was erased.</summary>
    [SerializeOrder(27)]
    public bool IsLastMessageSenderErased { get; set; }

    /// <summary>Its text, cut by <see cref="RoomPreviewRules.Cut"/>; empty when it has none or was recalled.</summary>
    [SerializeOrder(28)]
    public string LastMessagePreview { get; set; } = string.Empty;

    /// <summary>Its attachment, or <see cref="LastMessageAttachmentKind.None"/> when it has none or was recalled.</summary>
    [SerializeOrder(29)]
    public LastMessageAttachmentKind LastMessageAttachment { get; set; } = LastMessageAttachmentKind.None;

    /// <summary>Whether that message was recalled.</summary>
    [SerializeOrder(30)]
    public bool IsLastMessageRecalled { get; set; }

    /// <summary>Time of that message; without one, the time the caller joined the room. UTC Unix milliseconds.</summary>
    [SerializeOrder(31)]
    public long LastActivityAtUnixMs { get; set; }

    /// <summary>When that message disappears, UTC Unix milliseconds; 0 when it never does or there is none.</summary>
    [SerializeOrder(32)]
    public long LastMessageExpiresAtUnixMs { get; set; }

    /// <summary>Whether an administrator closed the room: members read it, nobody posts.</summary>
    [SerializeOrder(33)]
    public bool IsClosed { get; set; }
}
