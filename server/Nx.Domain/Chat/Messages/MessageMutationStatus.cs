// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Chat.Messages;

/// <summary>
/// Outcome of an edit or recall write against a stored message.
/// </summary>
public enum MessageMutationStatus
{
    /// <summary>The mutation committed and consumed one room sequence.</summary>
    Updated = 0,

    /// <summary>The message already had the requested state; nothing was written.</summary>
    NoOp = 1,

    /// <summary>The room or message does not exist in the organization.</summary>
    NotFound = 2,

    /// <summary>The actor may not mutate this message (not the author and no removal right).</summary>
    NotAuthor = 3,

    /// <summary>The message cannot be mutated in its current state (system, recalled, expired, or carrying an attachment for edit).</summary>
    NotEditable = 4,

    /// <summary>The author recall window has elapsed.</summary>
    WindowExpired = 5,

    /// <summary>The actor may no longer post in the room, so may not put new text into a message either.</summary>
    PostForbidden = 6,
}
