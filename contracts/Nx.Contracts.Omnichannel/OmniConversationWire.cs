// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Wire summary of one omnichannel customer conversation.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniConversationWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static OmniConversationWire Create() => new();

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Owning channel account identifier.</summary>
    [SerializeOrder(1)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Channel kind.</summary>
    [SerializeOrder(2)]
    public ChannelKind Channel { get; set; }

    /// <summary>Unified contact identifier.</summary>
    [SerializeOrder(3)]
    public Guid ContactId { get; set; }

    /// <summary>Contact display name.</summary>
    [SerializeOrder(4)]
    public string ContactDisplayName { get; set; } = string.Empty;

    /// <summary>Contact avatar storage object, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(5)]
    public Guid ContactAvatarObjectId { get; set; }

    /// <summary>Conversation state.</summary>
    [SerializeOrder(6)]
    public OmniConversationState State { get; set; }

    /// <summary>Latest message sequence.</summary>
    [SerializeOrder(7)]
    public long LastSeq { get; set; }

    /// <summary>Caller's last read sequence.</summary>
    [SerializeOrder(8)]
    public long LastReadSeq { get; set; }

    /// <summary>Unread message count for the caller.</summary>
    [SerializeOrder(9)]
    public int UnreadCount { get; set; }

    /// <summary>Latest message time in Unix milliseconds.</summary>
    [SerializeOrder(10)]
    public long LastMessageAtUnixMs { get; set; }

    /// <summary>Short preview of the latest message.</summary>
    [SerializeOrder(11)]
    public string LastMessagePreview { get; set; } = string.Empty;

    /// <summary>Assigned member identifiers.</summary>
    [SerializeOrder(12)]
    public Guid[] AssigneeMemberIds { get; set; } = [];

    /// <summary>Latest inbound message time in Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(13)]
    public long LastInboundAtUnixMs { get; set; }

    /// <summary>Tags applied to the conversation.</summary>
    [SerializeOrder(14)]
    public Guid[] TagIds { get; set; } = [];

    /// <summary>Whether the contact has a phone number.</summary>
    [SerializeOrder(15)]
    public bool HasPhone { get; set; }

    /// <summary>First unreplied inbound time in Unix milliseconds, or <c>0</c> when answered.</summary>
    [SerializeOrder(16)]
    public long WaitingSinceUnixMs { get; set; }

    /// <summary>Latest outbound message time in Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(17)]
    public long LastOutboundAtUnixMs { get; set; }
}
