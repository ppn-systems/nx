// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Messages;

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

    /// <summary>Optional UTC expiration timestamp for disappearing messages.</summary>
    public DateTimeOffset? ExpiresAtUtc { get; init; }

    /// <summary>Optional committed S3 attachment object identifier.</summary>
    public StorageObjectId? AttachmentObjectId { get; init; }

    /// <summary>
    /// The object a forward was asked for, when <see cref="AttachmentObjectId"/> is its copy: the append is refused when that
    /// one is no longer committed either.
    /// </summary>
    public StorageObjectId? ForwardedObjectId { get; init; }

    /// <summary>Attachment original file name.</summary>
    public string AttachmentFileName { get; init; } = string.Empty;

    /// <summary>Attachment MIME content type.</summary>
    public string AttachmentContentType { get; init; } = string.Empty;

    /// <summary>Attachment byte size.</summary>
    public long AttachmentSizeBytes { get; init; }

    /// <summary>Attachment image pixel width.</summary>
    public int AttachmentWidth { get; init; }

    /// <summary>Attachment image pixel height.</summary>
    public int AttachmentHeight { get; init; }

    /// <summary>The poll to write with the message, or <see langword="null"/>.</summary>
    public PollDraft? Poll { get; init; }
}
