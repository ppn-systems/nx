// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Messages;

/// <summary>
/// Command to send a message (or inline quote-reply) to a room.
/// </summary>
public sealed record SendMessageCommand
{
    /// <summary>Target room identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Client-generated UUIDv7 idempotency key.</summary>
    public required Guid ClientMessageId { get; init; }

    /// <summary>Optional inline quote-reply target message identifier in the same room.</summary>
    public MessageId? ReplyToMessageId { get; init; }

    /// <summary>Message text body.</summary>
    public required string Body { get; init; }

    /// <summary>Structured direct mention member identifiers.</summary>
    public IReadOnlyList<MemberId> MentionIds { get; init; } = [];

    /// <summary>Whether the message mentions all room members (<c>@all</c>).</summary>
    public bool MentionAll { get; init; }

    /// <summary>Optional committed S3 attachment object identifier.</summary>
    public StorageObjectId? AttachmentObjectId { get; init; }

    /// <summary>The validated poll the body asks, or <see langword="null"/> for an ordinary message.</summary>
    public PollDraft? Poll { get; init; }
}
