// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Outcome status of an atomic message append transaction in <see cref="IRoomTimelineStore"/>.
/// </summary>
public enum ChatStoreAppendStatus
{
    /// <summary>A new message was committed and assigned a gapless room sequence.</summary>
    Appended = 0,

    /// <summary>An existing message matching <c>(organization_id, sender_id, client_msg_id)</c> was returned idempotently.</summary>
    Duplicate = 1,

    /// <summary>The target room does not exist inside the organization.</summary>
    RoomNotFound = 2,

    /// <summary>The sender is not a member of the target room.</summary>
    NotMember = 3,

    /// <summary>The target room has been archived and is read-only.</summary>
    RoomArchived = 4,

    /// <summary>The room's posting policy prohibits this member from posting.</summary>
    PostForbidden = 5,

    /// <summary>The specified inline quote-reply target does not exist inside the same room and organization.</summary>
    InvalidReplyTarget = 6,

    /// <summary>The attachment was deleted or queued for deletion after it was checked; nothing was stored.</summary>
    AttachmentUnavailable = 7,

    /// <summary>The end time of a new poll is not in the future; nothing was stored.</summary>
    PollEndInPast = 8,
}
