// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Chat.Messages;

namespace Nx.Contracts.Omnichannel.Messages;

/// <summary>
/// Wire representation of one omnichannel message or internal note.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelMessageWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static ChannelMessageWire Create() => new();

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
    public MessageDirection Direction { get; set; }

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
    public DeliveryState DeliveryState { get; set; }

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
    public Reaction CustomerReaction { get; set; }

    /// <summary>Agent reaction on the message.</summary>
    [SerializeOrder(16)]
    public Reaction AgentReaction { get; set; }

    /// <summary>Provider id of the person who sent the message in a group; empty for direct conversations and own sends.</summary>
    [SerializeOrder(17)]
    public string SenderProviderUserId { get; set; } = string.Empty;

    /// <summary>Display name of the person who sent the message in a group; empty for direct conversations and own sends.</summary>
    [SerializeOrder(18)]
    public string SenderDisplayName { get; set; } = string.Empty;

    /// <summary>Change cursor of the message: it rises with every change a client shows.</summary>
    [SerializeOrder(19)]
    public long ModSeq { get; set; }

    /// <summary>What the agent can do about a failed or partially sent message; <see cref="DeliveryFailureReason.None"/> otherwise.</summary>
    [SerializeOrder(20)]
    public DeliveryFailureReason FailureReason { get; set; }

    /// <summary>The message's poll; <see cref="ChannelPollWire.HasPoll"/> is false for any other message and for a recalled one.</summary>
    [SerializeOrder(21)]
    public ChannelPollWire Poll { get; set; } = new();

    /// <summary>The message's friend request; <see cref="ChannelFriendInviteWire.HasInvite"/> is false for any other message.</summary>
    [SerializeOrder(22)]
    public ChannelFriendInviteWire FriendInvite { get; set; } = new();

    /// <summary>
    /// What an administrator removed from the message. When it is not <see cref="RemovedFileKind.None"/>, no name, type or
    /// size is sent; <see cref="AttachmentObjectId"/> is, so that a device drops its copy.
    /// </summary>
    [SerializeOrder(23)]
    public RemovedFileKind RemovedFile { get; set; }
}
