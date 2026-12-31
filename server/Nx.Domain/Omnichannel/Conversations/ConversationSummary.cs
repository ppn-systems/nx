// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>
/// A conversation as shown in one member's inbox: the conversation row plus contact display data,
/// the member's read position, the unread inbound count, and a last-message preview.
/// </summary>
public sealed record ConversationSummary
{
    /// <summary>Gets the conversation row.</summary>
    public required ConversationRecord Conversation { get; init; }

    /// <summary>Gets the contact display name.</summary>
    public string ContactDisplayName { get; init; } = string.Empty;

    /// <summary>Gets the contact avatar object id, when present.</summary>
    public Guid? ContactAvatarObjectId { get; init; }

    /// <summary>Gets the member's last read sequence (0 when never read).</summary>
    public long LastReadSeq { get; init; }

    /// <summary>Gets the number of inbound messages after <see cref="LastReadSeq"/>.</summary>
    public int UnreadCount { get; init; }

    /// <summary>Gets the first 120 characters of the last non-note message body.</summary>
    public string LastMessagePreview { get; init; } = string.Empty;

    /// <summary>Gets the shared pin, mute and manual-unread state; the default means no marker row.</summary>
    public ConversationMarkerState Marker { get; init; } = new();

    /// <summary>Gets the platform of the channel account that owns the conversation; <c>default</c> (0, no platform) only for a hand-built summary.</summary>
    public ChannelKind ChannelKind { get; init; }

    /// <summary>Gets the due time of the contact's open follow-up; <see langword="null"/> when there is none.</summary>
    public DateTimeOffset? FollowUpDueAt { get; init; }

    /// <summary>Whether the person is not a friend of the channel account; false means friend or not known.</summary>
    public bool IsStranger { get; init; }

    /// <summary>Gets the ids of the active and archived tags currently applied to the conversation, ordered by id.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    /// <summary>Gets the step of the contact's open deal; <see langword="null"/> = no open deal.</summary>
    public Guid? OpenDealStageId { get; init; }
}
