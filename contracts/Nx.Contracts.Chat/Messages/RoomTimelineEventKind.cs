// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Messages;

/// <summary>
/// Wire representation of a room timeline push event kind.
/// </summary>
public enum RoomTimelineEventKind : byte
{
    /// <summary>A new message was committed to the room timeline.</summary>
    MessageCreated = 1,

    /// <summary>A message body was edited; the push carries the full message snapshot with its new modification sequence.</summary>
    MessageEdited = 2,

    /// <summary>A message was recalled; the push carries a tombstone snapshot with no body or attachment.</summary>
    MessageRecalled = 3,

    /// <summary>The reactions of a message changed; the push carries the full viewer-neutral message snapshot with its new modification sequence.</summary>
    MessageReactionsChanged = 4,

    /// <summary>A poll was closed; the push carries the message snapshot with its new modification sequence.</summary>
    PollClosed = 5,
}
