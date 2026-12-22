// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Messages.C2S;

/// <summary>
/// Sends a message (optionally an inline quote-reply) to a chat room using <see cref="ClientMessageId"/> for idempotency.
/// </summary>
[Packet]
[PacketIdempotent]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendMessage : PacketBase<SendMessage>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Body"/>; must equal ChatDomainPolicy.MaxMessageBodyUtf8Bytes.</summary>
    public const int MaxBodyUtf8Bytes = 8192;

    /// <summary>Wire-level bound for <see cref="MentionIds"/>; must equal ChatDomainPolicy.MaxMentionsPerMessage.</summary>
    public const int MaxMentionIds = 50;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SendMessage;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Client-generated UUIDv7 idempotency key reused across retries.</summary>
    [SerializeOrder(1)]
    public Guid ClientMessageId { get; set; }

    /// <summary>Optional quoted target message identifier in the same room, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(2)]
    public Guid ReplyToMessageId { get; set; }

    /// <summary>Message text body (UTF-8, capped at 8 KB server-side).</summary>
    [SerializeOrder(3)]
    public string Body { get; set; } = string.Empty;

    /// <summary>Structured direct mention member identifiers.</summary>
    [SerializeOrder(4)]
    public Guid[] MentionIds { get; set; } = [];

    /// <summary>Whether the message mentions all members of the channel (<c>@all</c>).</summary>
    [SerializeOrder(5)]
    public bool MentionAll { get; set; }

    /// <summary>Optional committed S3 attachment object identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(6)]
    public Guid AttachmentObjectId { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.WithinUtf8Bytes(this.Body, MaxBodyUtf8Bytes))
        {
            failureReason = "Body exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.MentionIds, MaxMentionIds))
        {
            failureReason = "MentionIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
