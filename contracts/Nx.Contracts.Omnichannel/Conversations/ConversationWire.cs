// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Conversations;

/// <summary>
/// Wire summary of one omnichannel customer conversation.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ConversationWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static ConversationWire Create() => new();

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Owning channel account identifier.</summary>
    [SerializeOrder(1)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Channel kind.</summary>
    [SerializeOrder(2)]
    public ChannelKind Channel { get; set; }

    /// <summary>Unified contact identifier.</summary>
    [SerializeOrder(3)]
    public Guid ContactId { get; set; }

    /// <summary>Contact display name.</summary>
    [SerializeOrder(4)]
    public string ContactDisplayName { get; set; } = string.Empty;

    /// <summary>Contact avatar storage object, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(5)]
    public Guid ContactAvatarObjectId { get; set; }

    /// <summary>Conversation state.</summary>
    [SerializeOrder(6)]
    public ConversationState State { get; set; }

    /// <summary>Latest message sequence.</summary>
    [SerializeOrder(7)]
    public long LastSeq { get; set; }

    /// <summary>Caller's last read sequence.</summary>
    [SerializeOrder(8)]
    public long LastReadSeq { get; set; }

    /// <summary>Unread message count for the caller.</summary>
    [SerializeOrder(9)]
    public int UnreadCount { get; set; }

    /// <summary>Latest message time in Unix milliseconds.</summary>
    [SerializeOrder(10)]
    public long LastMessageAtUnixMs { get; set; }

    /// <summary>Short preview of the latest message.</summary>
    [SerializeOrder(11)]
    public string LastMessagePreview { get; set; } = string.Empty;

    /// <summary>Assigned member identifiers.</summary>
    [SerializeOrder(12)]
    public Guid[] AssigneeMemberIds { get; set; } = [];

    /// <summary>Tags applied to the conversation.</summary>
    [SerializeOrder(13)]
    public Guid[] TagIds { get; set; } = [];

    /// <summary>Whether the conversation is direct or a group.</summary>
    [SerializeOrder(14)]
    public ChannelConversationKind Kind { get; set; }

    /// <summary>Group member count; <c>0</c> when unknown or not a group.</summary>
    [SerializeOrder(15)]
    public int GroupMemberCount { get; set; }

    /// <summary>Whether the conversation is pinned (shared by every member of the channel account).</summary>
    [SerializeOrder(16)]
    public bool Pinned { get; set; }

    /// <summary>End of the mute as Unix milliseconds, <c>0</c> when never muted, <c>-1</c> when muted forever; a past value means the mute expired.</summary>
    [SerializeOrder(17)]
    public long MutedUntilUnixMs { get; set; }

    /// <summary>Whether the conversation is manually marked unread.</summary>
    [SerializeOrder(18)]
    public bool ManualUnread { get; set; }

    /// <summary>
    /// Time in Unix milliseconds from which the platform no longer accepts a reply to the customer, computed by the server;
    /// <c>0</c> = the platform has no reply window. A past value means the window is closed.
    /// </summary>
    [SerializeOrder(19)]
    public long ReplyDeadlineAtUnixMs { get; set; }

    /// <summary>Highest change cursor among the conversation's messages: a client behind it has changes to read.</summary>
    [SerializeOrder(20)]
    public long LastModSeq { get; set; }

    /// <summary>Step of the contact's open deal; <see cref="Guid.Empty"/> = no open deal.</summary>
    [SerializeOrder(21)]
    public Guid OpenDealStageId { get; set; }

    /// <summary>Due time of the contact's open follow-up in Unix milliseconds; <c>0</c> = none.</summary>
    [SerializeOrder(22)]
    public long FollowUpDueAtUnixMs { get; set; }

    /// <summary>Whether the person is not a friend of the channel account; false means friend or not known.</summary>
    [SerializeOrder(23)]
    public bool IsStranger { get; set; }
}
