// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Messages.C2S;

/// <summary>
/// Client request sending an outbound message to the customer.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendChannelMessage : PacketBase<SendChannelMessage>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Body"/>; must equal <c>OutboundMessageService.MaxBodyLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxBody = 4000 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Mentions"/>.</summary>
    public const int MaxMentions = ChannelMentionWire.MaxPerMessage;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SendChannelMessage;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Client-generated dedupe identifier.</summary>
    [SerializeOrder(1)]
    public Guid ClientMessageId { get; set; }

    /// <summary>Message text.</summary>
    [SerializeOrder(2)]
    public string Body { get; set; } = string.Empty;

    /// <summary>Attachment storage object, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(3)]
    public Guid AttachmentObjectId { get; set; }

    /// <summary>Quoted message identifier, or <see cref="Guid.Empty"/> for no quote.</summary>
    [SerializeOrder(4)]
    public Guid QuotedMessageId { get; set; }

    /// <summary>Outbound @mentions over <see cref="Body"/>; empty for a message that mentions nobody.</summary>
    [SerializeOrder(5)]
    public ChannelMentionWire[] Mentions { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Body, MaxBody))
        {
            failureReason = "Body exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Mentions, MaxMentions))
        {
            failureReason = "Mentions exceed the wire bound.";
            return false;
        }

        foreach (ChannelMentionWire mention in this.Mentions)
        {
            if (mention is null || !mention.IsWithinBounds())
            {
                failureReason = "A mention is missing or exceeds the wire bound.";
                return false;
            }
        }

        failureReason = null;
        return true;
    }
}
