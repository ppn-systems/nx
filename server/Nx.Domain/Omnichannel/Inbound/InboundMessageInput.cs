// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Domain.Omnichannel.Inbound;

/// <summary>Normalized inbound (or self-sent) provider message applied to a conversation.</summary>
public sealed record InboundMessageInput
{
    /// <summary>Receiving channel account.</summary>
    public required Guid ChannelAccountId { get; init; }

    /// <summary>Provider thread identifier.</summary>
    public required string ProviderThreadId { get; init; }

    /// <summary>Provider user id of the thread counterpart (the external contact).</summary>
    public required string ProviderUserId { get; init; }

    /// <summary>Counterpart display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Counterpart avatar URL.</summary>
    public string? AvatarUrl { get; init; }

    /// <summary>Provider message identifier used for dedupe.</summary>
    public required string ProviderMessageId { get; init; }

    /// <summary>Provider client message identifier, needed later to quote or react.</summary>
    public string ProviderCliMessageId { get; init; } = string.Empty;

    /// <summary>Provider id of the message this one replies to; empty for none.</summary>
    public string QuotedProviderMessageId { get; init; } = string.Empty;

    /// <summary>Message text.</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>Provider send time (UTC).</summary>
    public DateTimeOffset SentAt { get; init; }

    /// <summary>True when the account itself sent the message (stored as outbound/sent).</summary>
    public bool IsSelf { get; init; }

    /// <summary>Attachment storage object.</summary>
    public Guid? AttachmentObjectId { get; init; }

    /// <summary>Attachment file name.</summary>
    public string AttachmentFileName { get; init; } = string.Empty;

    /// <summary>Attachment MIME type.</summary>
    public string AttachmentContentType { get; init; } = string.Empty;

    /// <summary>Attachment size in bytes.</summary>
    public long AttachmentSizeBytes { get; init; }

    /// <summary>Gets the conversation kind; for a group, <see cref="ProviderUserId"/> is the namespaced group identity and <see cref="DisplayName"/> the group title.</summary>
    public ChannelConversationKind Kind { get; init; }

    /// <summary>Gets the group member count; <c>0</c> when unknown or not a group.</summary>
    public int GroupMemberCount { get; init; }

    /// <summary>Gets the provider id of the person who sent the message in a group; empty otherwise.</summary>
    public string SenderProviderUserId { get; init; } = string.Empty;

    /// <summary>Gets the display name of the person who sent the message in a group; empty otherwise.</summary>
    public string SenderDisplayName { get; init; } = string.Empty;

    /// <summary>Gets what the message says about a group poll, or <see langword="null"/> when it is about none.</summary>
    public InboundPoll? Poll { get; init; }
}
