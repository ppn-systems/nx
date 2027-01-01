// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>Committed omnichannel message in a conversation timeline.</summary>
public sealed record ChannelMessageRecord
{
    /// <summary>Owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Owning conversation.</summary>
    public required Guid ConversationId { get; init; }

    /// <summary>Immutable per-conversation sequence.</summary>
    public long Seq { get; init; }

    /// <summary>Message identifier (UUIDv7).</summary>
    public required Guid Id { get; init; }

    /// <summary>Message direction.</summary>
    public required MessageDirection Direction { get; init; }

    /// <summary>Provider message identifier, when known.</summary>
    public string? ProviderMessageId { get; init; }

    /// <summary>Client idempotency key for agent-authored messages.</summary>
    public Guid? ClientMessageId { get; init; }

    /// <summary>Authoring member for outbound messages and notes.</summary>
    public Guid? SenderMemberId { get; init; }

    /// <summary>Message text.</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>Attachment storage object.</summary>
    public Guid? AttachmentObjectId { get; init; }

    /// <summary>Attachment file name.</summary>
    public string AttachmentFileName { get; init; } = string.Empty;

    /// <summary>Attachment MIME type.</summary>
    public string AttachmentContentType { get; init; } = string.Empty;

    /// <summary>Attachment size in bytes.</summary>
    public long AttachmentSizeBytes { get; init; }

    /// <summary>Delivery state.</summary>
    public DeliveryState DeliveryState { get; init; }

    /// <summary>Why a failed or partially sent message was not sent; <see cref="DeliveryFailureReason.None"/> otherwise.</summary>
    public DeliveryFailureReason FailureReason { get; init; }

    /// <summary>UTC creation time.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Provider client message identifier (needed with <see cref="ProviderMessageId"/> to quote or react).</summary>
    public string? ProviderCliMessageId { get; init; }

    /// <summary>Quoted message in the same conversation, when this message quotes one.</summary>
    public Guid? QuotedMessageId { get; init; }

    /// <summary>UTC time the message was recalled, or <see langword="null"/>. The body is kept for history and audit.</summary>
    public DateTimeOffset? RecalledAt { get; init; }

    /// <summary>The customer's reaction to this message.</summary>
    public Reaction CustomerReaction { get; init; }

    /// <summary>The agents' reaction to this message.</summary>
    public Reaction AgentReaction { get; init; }

    /// <summary>Gets the provider id of the person who sent the message in a group; empty otherwise.</summary>
    public string SenderProviderUserId { get; init; } = string.Empty;

    /// <summary>Gets the display name of the person who sent the message in a group; empty otherwise.</summary>
    public string SenderDisplayName { get; init; } = string.Empty;

    /// <summary>Gets the change cursor the database stamped on the last insert or visible change of the row.</summary>
    public long ModSeq { get; init; }

    /// <summary>Gets the poll the message stands for, or <see langword="null"/> for any other message.</summary>
    public ChannelPollRecord? Poll { get; init; }

    /// <summary>The friend request the message carries, or <see langword="null"/>.</summary>
    public ChannelFriendInviteRecord? FriendInvite { get; init; }

    /// <summary>
    /// What an administrator removed from the message. When it is not <see cref="RemovedFileKind.None"/>, the name, type
    /// and size are empty and <see cref="AttachmentObjectId"/> stays, so that a device can drop its copy.
    /// </summary>
    public RemovedFileKind RemovedFile { get; init; }
}
