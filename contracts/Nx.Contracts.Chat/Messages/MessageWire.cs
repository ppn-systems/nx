// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Chat.Polls;

namespace Nx.Contracts.Chat.Messages;

/// <summary>
/// Packable wire representation of a chat message in a room timeline.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class MessageWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static MessageWire Create() => new();

    /// <summary>Unique message identifier (UUIDv7).</summary>
    [SerializeOrder(0)]
    public Guid MessageId { get; set; }

    /// <summary>Owning room identifier.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary>Immutable per-room timeline sequence number.</summary>
    [SerializeOrder(2)]
    public long RoomSeq { get; set; }

    /// <summary>Per-room sequence of the latest mutation applied to this message.</summary>
    [SerializeOrder(3)]
    public long ModSeq { get; set; }

    /// <summary>Member that sent the message.</summary>
    [SerializeOrder(4)]
    public Guid SenderMemberId { get; set; }

    /// <summary>Client-generated idempotency key, or <see cref="Guid.Empty"/> for system messages.</summary>
    [SerializeOrder(5)]
    public Guid ClientMessageId { get; set; }

    /// <summary>Message kind.</summary>
    [SerializeOrder(6)]
    public MessageKind Kind { get; set; }

    /// <summary>Target message identifier for an inline quote-reply in the same room, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(7)]
    public Guid ReplyToMessageId { get; set; }

    /// <summary>Message body text, or empty when recalled.</summary>
    [SerializeOrder(8)]
    public string Body { get; set; } = string.Empty;

    /// <summary>Structured direct mention member identifiers.</summary>
    [SerializeOrder(9)]
    public Guid[] MentionIds { get; set; } = [];

    /// <summary>Whether this message mentions all room members (<c>@all</c>).</summary>
    [SerializeOrder(10)]
    public bool MentionAll { get; set; }

    /// <summary>Creation timestamp in UTC Unix milliseconds.</summary>
    [SerializeOrder(11)]
    public long CreatedAtUnixMs { get; set; }

    /// <summary>Last edit timestamp in UTC Unix milliseconds, or <c>0</c> if unedited.</summary>
    [SerializeOrder(12)]
    public long EditedAtUnixMs { get; set; }

    /// <summary>Whether the message has been recalled or removed by a moderator.</summary>
    [SerializeOrder(13)]
    public bool IsRecalled { get; set; }

    /// <summary>Whether the message is currently pinned in the room.</summary>
    [SerializeOrder(14)]
    public bool IsPinned { get; set; }

    /// <summary>Committed S3 attachment object identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(15)]
    public Guid AttachmentObjectId { get; set; }

    /// <summary>Original attachment file name, or empty when there is no attachment.</summary>
    [SerializeOrder(16)]
    public string AttachmentFileName { get; set; } = string.Empty;

    /// <summary>Attachment MIME content type.</summary>
    [SerializeOrder(17)]
    public string AttachmentContentType { get; set; } = string.Empty;

    /// <summary>Attachment byte size.</summary>
    [SerializeOrder(18)]
    public long AttachmentSizeBytes { get; set; }

    /// <summary>Optional attachment image width in pixels.</summary>
    [SerializeOrder(19)]
    public int AttachmentWidth { get; set; }

    /// <summary>Optional attachment image height in pixels.</summary>
    [SerializeOrder(20)]
    public int AttachmentHeight { get; set; }

    /// <summary>Expiration timestamp in UTC Unix milliseconds for disappearing messages, or <c>0</c>.</summary>
    [SerializeOrder(21)]
    public long ExpiresAtUnixMs { get; set; }

    /// <summary>Aggregated reactions, one chip per distinct emoji.</summary>
    [SerializeOrder(22)]
    public ReactionWire[] Reactions { get; set; } = [];

    /// <summary>True when the sender's personal data was erased; clients show a localized "deleted user" label.</summary>
    [SerializeOrder(23)]
    public bool SenderErased { get; set; }

    /// <summary>The poll of the message, one element or none.</summary>
    [SerializeOrder(24)]
    public PollWire[] Polls { get; set; } = [];

    /// <summary>
    /// What an administrator removed from the message. When it is not <see cref="RemovedFileKind.None"/>, no name, type or
    /// size of the file is set, and the body is empty when it was only the text generated from the file name.
    /// </summary>
    [SerializeOrder(25)]
    public RemovedFileKind RemovedFile { get; set; }
}
