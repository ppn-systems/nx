// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Core.Rooms;

/// <summary>
/// Immutable client representation of an internal chat room or omnichannel customer conversation.
/// </summary>
public sealed record ConversationRoomItem
{
    /// <summary>Room identifier.</summary>
    public required Guid RoomId { get; init; }

    /// <summary>Workspace section.</summary>
    public required WorkspaceSection Section { get; init; }

    /// <summary>Room kind.</summary>
    public required ConversationKind Kind { get; init; }

    /// <summary>
    /// External channel platform of an omnichannel conversation; <see langword="null"/> for internal chat. A non-zero undefined value is kept as is and resolves
    /// to "no capabilities" through the tables; zero (what a cache written before the enum was replaced stored for internal chat) reads as <see langword="null"/>.
    /// </summary>
    public ChannelKind? ExternalChannel
    {
        get;
        init => field = value is ChannelKind kind && kind == 0 ? null : value;
    }

    /// <summary>Display title (channel name, DM peer name, or merged customer name).</summary>
    public required string Title { get; init; }

    /// <summary>
    /// The customer's name as the server holds it (omnichannel). Empty when there is none, as for an erased contact:
    /// <see cref="Title"/> then shows a placeholder, which is not a name.
    /// </summary>
    public string ContactName { get; init; } = string.Empty;

    /// <summary>Room topic or channel subtitle.</summary>
    public string Topic { get; init; } = string.Empty;

    /// <summary>Avatar palette index (<c>0..5</c>).</summary>
    public int AvatarColorIndex { get; init; }

    /// <summary>Whether the conversation is pinned to the top.</summary>
    public bool IsPinned { get; init; }

    /// <summary>Whether notifications are muted.</summary>
    public bool IsMuted { get; init; }

    /// <summary>Whether the conversation is manually marked unread (shared marker).</summary>
    public bool IsMarkedUnread { get; init; }

    /// <summary>Whether the room is in audited read-only oversee mode (hides composer).</summary>
    public bool IsOverseeReadOnly { get; init; }

    /// <summary>Whether an overseen channel was deleted; it stays readable for oversee.</summary>
    public bool IsDeleted { get; init; }

    /// <summary>Current room head sequence.</summary>
    public long LastSeq { get; init; }

    /// <summary>Highest read sequence acknowledged by this member.</summary>
    public long LastReadSeq { get; init; }

    /// <summary>Unread message count.</summary>
    public int UnreadCount { get; init; }

    /// <summary>Direct mention count.</summary>
    public int MentionCount { get; init; }

    /// <summary>Organization unit kind when this room is the managed room of a class, campus or team; otherwise <see cref="OrganizationUnitKind.None"/>.</summary>
    public OrganizationUnitKind ManagedUnitKind { get; init; }

    /// <summary>Member count for channels.</summary>
    public int MemberCount { get; init; }

    /// <summary>Preview snippet of the latest message.</summary>
    public string LastMessagePreview { get; init; } = string.Empty;

    /// <summary>Sender prefix for the preview snippet (e.g. <c>Bạn: </c> or <c>Minh Anh: </c>).</summary>
    public string LastMessageSenderPrefix { get; init; } = string.Empty;

    /// <summary>Who wrote the previewed message, or <see cref="Guid.Empty"/> without one.</summary>
    public Guid LastMessageSenderId { get; init; }

    /// <summary>The sender of the previewed message was erased; told by the server, not stored.</summary>
    public bool IsLastMessageSenderErased { get; init; }

    /// <summary>
    /// Whether the preview was made from a message whose file an administrator had removed, so that it says nothing of
    /// that file any more.
    /// </summary>
    public bool IsLastMessageFileRemoved { get; init; }

    /// <summary>
    /// The room sequence of the message an internal room previews, which the head passes with every edit or reaction;
    /// 0 when there is none or the server has not numbered it.
    /// </summary>
    public long LastMessageSeq { get; init; }

    /// <summary>When the previewed message disappears, taking the preview with it; <see langword="null"/> when never.</summary>
    public DateTimeOffset? LastMessageExpiresAtUtc { get; init; }

    /// <summary>UTC timestamp of the latest activity.</summary>
    public DateTimeOffset LastActivityAtUtc { get; init; }

    /// <summary>Optional pinned message banner preview.</summary>
    public string? PinnedMessagePreview { get; init; }

    /// <summary>Optional pinned message ID for jump-to-pin.</summary>
    public Guid? PinnedMessageId { get; init; }

    /// <summary>Assigned agent member identifiers (omnichannel multi-agent assignment).</summary>
    public IReadOnlyList<Guid> AssigneeMemberIds { get; init; } = [];

    /// <summary>Assigned agent display summary (omnichannel).</summary>
    public string AssigneeName { get; init; } = string.Empty;

    /// <summary>Unified omnichannel contact identifier, or <see cref="Guid.Empty"/>.</summary>
    // Persisted name in the local store; do not change.
    [JsonPropertyName("OmniContactId")]
    public Guid ChannelContactId { get; init; }

    /// <summary>Channel account the omnichannel conversation belongs to, or <see cref="Guid.Empty"/>.</summary>
    // Persisted name in the local store; do not change.
    [JsonPropertyName("OmniChannelAccountId")]
    public Guid ChannelAccountId { get; init; }

    /// <summary>True when replies to the customer cannot be sent right now.</summary>
    public bool IsExternalSendUnavailable { get; init; }

    /// <summary>A multi-party conversation the connected account belongs to; false for direct and internal rooms.</summary>
    public bool IsGroup { get; init; }

    /// <summary>Participant count of a group conversation; 0 = unknown.</summary>
    public int GroupMemberCount { get; init; }

    /// <summary>
    /// Organization tag identifiers applied to the conversation (omnichannel). Live server state: never written to
    /// the local cache, it is re-synced from the server on every load.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<Guid> ChannelTagIds { get; init; } = [];

    /// <summary>
    /// Step of the customer's open deal, or <see cref="Guid.Empty"/>. Live server state, never written to the local cache.
    /// </summary>
    [JsonIgnore]
    public Guid OpenDealStageId { get; init; }

    /// <summary>
    /// When the customer's open task is due, or <see langword="null"/>. Live server state, never written to the local cache.
    /// </summary>
    [JsonIgnore]
    public DateTimeOffset? TaskDueUtc { get; init; }

    /// <summary>
    /// Customer phone or external handle (omnichannel). Personal data: never written to the local cache; after a start it
    /// is there once the customer's details are loaded.
    /// </summary>
    [JsonIgnore]
    public string CustomerHandle { get; init; } = string.Empty;

    /// <summary>
    /// When the platform stops accepting replies to the customer, as computed by the server; <see langword="null"/> when it has no
    /// reply window.
    /// </summary>
    public DateTimeOffset? ReplyDeadlineUtc { get; init; }

    /// <summary>The server refused a reply as too late for <see cref="ReplyDeadlineUtc"/>, whatever this device's clock says.</summary>
    public bool IsReplyRefusedAsLate { get; init; }

    /// <summary>Whether a reply to the customer can no longer be sent at <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">This device's current time.</param>
    /// <returns><see langword="true"/> when the reply window is closed.</returns>
    public bool IsReplyWindowClosed(DateTimeOffset nowUtc)
        => this.IsReplyRefusedAsLate || nowUtc >= this.ReplyDeadlineUtc;

    /// <summary>Peer member identifier for 1-1 direct conversations.</summary>
    public Guid PeerMemberId { get; init; }

    /// <summary>S3-backed group/channel or peer avatar object identifier.</summary>
    public Guid AvatarObjectId { get; init; }

    /// <summary>Cached avatar image bytes, if available.</summary>
    public byte[]? AvatarBytes { get; init; }

    /// <summary>UTC timestamp until muted, <see cref="DateTimeOffset.MaxValue"/> when indefinitely, or <see langword="null"/>.</summary>
    public DateTimeOffset? MutedUntilUtc { get; init; }

    /// <summary>Whether the conversation is hidden from the default sidebar.</summary>
    public bool IsHidden { get; init; }

    /// <summary>Caller's role inside the room.</summary>
    public RoomMemberRole MyRole { get; init; } = RoomMemberRole.Member;

    /// <summary>Standard member capability flags configured for the room.</summary>
    public RoomMemberPermissions MemberPermissions { get; init; } = RoomMemberPermissions.All;

    /// <summary>Whether messages from room owner/moderators are highlighted.</summary>
    public bool HighlightAdminMessages { get; init; } = true;

    /// <summary>Whether newly joined members can view prior room history.</summary>
    public bool AllowNewMemberHistory { get; init; } = true;

    /// <summary>Disappearing message lifetime in seconds (<c>0</c> = disabled).</summary>
    public int DisappearingSeconds { get; init; }

    /// <summary>True when this 1-1 direct conversation is with a colleague who is not in the caller's friend list.</summary>
    public bool IsStranger { get; init; }

    /// <summary>
    /// Whether the server says the customer asked to be a friend of the account and is not one. False means friend or not
    /// known. It is not <see cref="IsStranger"/>, which is the client's own fact about a member.
    /// </summary>
    public bool IsCustomerStranger { get; init; }

    /// <summary>Stored per-member notification level.</summary>
    public NotifyLevel NotifyLevel { get; init; } = NotifyLevel.Default;

    /// <summary>Whether the room's "block sharing" deterrence flag is on (honest-client enforcement only).</summary>
    public bool IsSharingBlocked { get; init; }

    /// <summary>
    /// True when forward, copy, save and download are refused for this room. A customer conversation never is,
    /// whatever its flag says.
    /// </summary>
    public bool BlocksSharing => this.Section != WorkspaceSection.Omnichannel && this.IsSharingBlocked;

    /// <summary>Whether an administrator closed the room: nobody can post, everybody can still read.</summary>
    public bool IsClosed { get; init; }
}
