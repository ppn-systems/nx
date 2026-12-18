// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Wire representation of one omnichannel message or internal note.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniMessageWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static OmniMessageWire Create() => new();

    /// <summary>Message identifier.</summary>
    [SerializeOrder(0)]
    public Guid MessageId { get; set; }

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(1)]
    public Guid ConversationId { get; set; }

    /// <summary>Monotonic per-conversation sequence.</summary>
    [SerializeOrder(2)]
    public long Seq { get; set; }

    /// <summary>Message direction or nature.</summary>
    [SerializeOrder(3)]
    public OmniMessageDirection Direction { get; set; }

    /// <summary>Sending member, or <see cref="Guid.Empty"/> for inbound.</summary>
    [SerializeOrder(4)]
    public Guid SenderMemberId { get; set; }

    /// <summary>Client-generated dedupe identifier.</summary>
    [SerializeOrder(5)]
    public Guid ClientMessageId { get; set; }

    /// <summary>Message text.</summary>
    [SerializeOrder(6)]
    public string Body { get; set; } = string.Empty;

    /// <summary>Attachment storage object, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(7)]
    public Guid AttachmentObjectId { get; set; }

    /// <summary>Attachment file name, or empty.</summary>
    [SerializeOrder(8)]
    public string AttachmentFileName { get; set; } = string.Empty;

    /// <summary>Attachment content type, or empty.</summary>
    [SerializeOrder(9)]
    public string AttachmentContentType { get; set; } = string.Empty;

    /// <summary>Attachment size in bytes, or <c>0</c>.</summary>
    [SerializeOrder(10)]
    public long AttachmentSizeBytes { get; set; }

    /// <summary>Outbound delivery state.</summary>
    [SerializeOrder(11)]
    public OmniDeliveryState DeliveryState { get; set; }

    /// <summary>Creation time in Unix milliseconds.</summary>
    [SerializeOrder(12)]
    public long CreatedAtUnixMs { get; set; }

    /// <summary>Quoted message identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(13)]
    public Guid QuotedMessageId { get; set; }

    /// <summary>Whether the message was recalled.</summary>
    [SerializeOrder(14)]
    public bool IsRecalled { get; set; }

    /// <summary>Customer reaction on the message.</summary>
    [SerializeOrder(15)]
    public OmniReaction CustomerReaction { get; set; }

    /// <summary>Agent reaction on the message.</summary>
    [SerializeOrder(16)]
    public OmniReaction AgentReaction { get; set; }
}
