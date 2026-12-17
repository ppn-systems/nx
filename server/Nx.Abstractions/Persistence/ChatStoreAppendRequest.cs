// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Input parameters for <see cref="IRoomTimelineStore.AppendMessageAsync"/>.
/// </summary>
public sealed record ChatStoreAppendRequest
{
    /// <summary>Target room identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Server-generated UUIDv7 candidate message identifier.</summary>
    public required MessageId CandidateMessageId { get; init; }

    /// <summary>Authenticated sender member identifier.</summary>
    public required MemberId SenderId { get; init; }

    /// <summary>Optional client-generated idempotency key.</summary>
    public Guid? ClientMessageId { get; init; }

    /// <summary>Message kind.</summary>
    public MessageKind Kind { get; init; }

    /// <summary>Optional inline quote-reply target message identifier in the same room.</summary>
    public MessageId? ReplyToMessageId { get; init; }

    /// <summary>Message body text.</summary>
    public required string Body { get; init; }

    /// <summary>Validated direct mention member identifiers.</summary>
    public IReadOnlyList<MemberId> MentionIds { get; init; } = [];

    /// <summary>Whether the message mentions all room members (<c>@all</c>).</summary>
    public bool MentionAll { get; init; }

    /// <summary>Server UTC timestamp.</summary>
    public DateTimeOffset NowUtc { get; init; }
}
