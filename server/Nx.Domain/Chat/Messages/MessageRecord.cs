// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Messages;

/// <summary>
/// Domain representation of a committed message in a room timeline.
/// </summary>
public sealed record MessageRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Unique message identifier (UUIDv7).</summary>
    public required MessageId Id { get; init; }

    /// <summary>Owning room identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Immutable per-room timeline sequence number.</summary>
    public long RoomSeq { get; init; }

    /// <summary>Per-room sequence of the latest mutation applied to this message.</summary>
    public long ModSeq { get; init; }

    /// <summary>Sender member identifier.</summary>
    public required MemberId SenderId { get; init; }

    /// <summary>Client-generated UUIDv7 idempotency key, or <see langword="null"/> for system messages.</summary>
    public Guid? ClientMessageId { get; init; }

    /// <summary>Message kind.</summary>
    public MessageKind Kind { get; init; }

    /// <summary>Inline quote-reply target in the same room, or <see langword="null"/> for top-level messages.</summary>
    public MessageId? ReplyToMessageId { get; init; }

    /// <summary>Message body text, or <see langword="null"/> after recall/purge.</summary>
    public string? Body { get; init; }

    /// <summary>Structured direct mention member identifiers.</summary>
    public IReadOnlyList<MemberId> MentionIds { get; init; } = [];

    /// <summary>Whether the message mentions all room members (<c>@all</c>).</summary>
    public bool MentionAll { get; init; }

    /// <summary>UTC creation timestamp.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>UTC timestamp of last edit, or <see langword="null"/>.</summary>
    public DateTimeOffset? EditedAt { get; init; }

    /// <summary>UTC timestamp of recall/removal, or <see langword="null"/>.</summary>
    public DateTimeOffset? RecalledAt { get; init; }

    /// <summary>UTC timestamp when pinned, or <see langword="null"/>.</summary>
    public DateTimeOffset? PinnedAt { get; init; }

    /// <summary>UTC expiration timestamp for disappearing messages, or <see langword="null"/>.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>True when the sender's personal data was erased (read paths only; always false on write-returning paths).</summary>
    public bool SenderErased { get; init; }

    /// <summary>
    /// Writer of the quoted message. Only the append of a send sets it, for the push that announces the message; every
    /// read leaves it null. Null without a quote and when that writer's personal data was erased.
    /// </summary>
    public MemberId? QuotedSenderId { get; init; }

    /// <summary>Committed S3 attachment object identifier, or <see langword="null"/>.</summary>
    public StorageObjectId? AttachmentObjectId { get; init; }

    /// <summary>Original attachment file name.</summary>
    public string AttachmentFileName { get; init; } = string.Empty;

    /// <summary>Attachment MIME content type.</summary>
    public string AttachmentContentType { get; init; } = string.Empty;

    /// <summary>Attachment byte size.</summary>
    public long AttachmentSizeBytes { get; init; }

    /// <summary>Attachment image pixel width.</summary>
    public int AttachmentWidth { get; init; }

    /// <summary>Attachment image pixel height.</summary>
    public int AttachmentHeight { get; init; }

    /// <summary>
    /// What an administrator removed. A read path then gives no file name, type or size and no generated text;
    /// <see cref="AttachmentObjectId"/> stays when it is still stored, so that a device can drop its copy.
    /// </summary>
    public RemovedFileKind RemovedFile { get; init; }

    /// <summary>Aggregated reactions, one chip per distinct emoji; empty for recalled messages.</summary>
    public IReadOnlyList<MessageReactionSummary> Reactions { get; init; } = [];

    /// <summary>The poll of the message, or <see langword="null"/>; none on a recalled message.</summary>
    public PollRecord? Poll { get; init; }
}
