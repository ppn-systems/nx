// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat;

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

    /// <summary>Sender member identifier.</summary>
    [SerializeOrder(4)]
    public Guid SenderId { get; set; }

    /// <summary>Client-generated idempotency key, or <see cref="Guid.Empty"/> for system messages.</summary>
    [SerializeOrder(5)]
    public Guid ClientMessageId { get; set; }

    /// <summary>Message kind.</summary>
    [SerializeOrder(6)]
    public MessageKindWire Kind { get; set; }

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
}
