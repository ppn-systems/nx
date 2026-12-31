// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>Pure rules for omnichannel outbound messages, internal notes, quotes and sendable attachments.</summary>
public static class OutboundMessageRules
{
    /// <summary>Maximum trimmed body length in characters for a reply or an internal note.</summary>
    public const int MaxBodyLength = 4000;

    /// <summary>Checks the shape of an outbound send (ids, body length, attachment/quote exclusivity).</summary>
    /// <param name="conversationId">Target conversation id.</param>
    /// <param name="clientMessageId">Client message id used for deduplication.</param>
    /// <param name="trimmedBody">Already trimmed body.</param>
    /// <param name="hasAttachment">Whether an attachment is present.</param>
    /// <param name="hasQuote">Whether a quoted message is present.</param>
    /// <returns><see langword="true"/> when the shape is valid.</returns>
    public static bool IsValidSend(Guid conversationId, Guid clientMessageId, string trimmedBody, bool hasAttachment, bool hasQuote)
    {
        ArgumentNullException.ThrowIfNull(trimmedBody);

        return conversationId != Guid.Empty
            && clientMessageId != Guid.Empty
            && trimmedBody.Length <= MaxBodyLength
            && (trimmedBody.Length != 0 || hasAttachment)
            && !(hasAttachment && hasQuote);
    }

    /// <summary>Checks the shape of an internal note (ids and trimmed body length 1..<see cref="MaxBodyLength"/>).</summary>
    /// <param name="conversationId">Target conversation id.</param>
    /// <param name="clientMessageId">Client message id used for deduplication.</param>
    /// <param name="trimmedBody">Already trimmed body.</param>
    /// <returns><see langword="true"/> when the shape is valid.</returns>
    public static bool IsValidNote(Guid conversationId, Guid clientMessageId, string trimmedBody)
    {
        ArgumentNullException.ThrowIfNull(trimmedBody);

        return conversationId != Guid.Empty
            && clientMessageId != Guid.Empty
            && trimmedBody.Length is not (0 or > MaxBodyLength);
    }

    /// <summary>Checks that a message carries both provider ids a provider action needs.</summary>
    /// <param name="message">The stored message.</param>
    /// <returns><see langword="true"/> when both provider ids are present.</returns>
    public static bool HasProviderIds(ChannelMessageRecord message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return !string.IsNullOrEmpty(message.ProviderMessageId) && !string.IsNullOrEmpty(message.ProviderCliMessageId);
    }

    /// <summary>Checks that a message may be quoted: same conversation, not a note, not recalled, not a poll, provider-addressable.</summary>
    /// <param name="message">The candidate quoted message.</param>
    /// <param name="conversationId">The conversation being replied in.</param>
    /// <param name="platform">The capability row of the conversation's platform: whether it quotes, and by which ids.</param>
    /// <returns><see langword="true"/> when quotable.</returns>
    public static bool IsQuotable(ChannelMessageRecord message, Guid conversationId, ChannelCapabilities platform)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(platform);

        return platform.Quotes
            && message.ConversationId == conversationId
            && message.Direction != MessageDirection.InternalNote
            && message.RecalledAt is null
            && message.Poll is null
            && !string.IsNullOrEmpty(message.ProviderMessageId)
            && (!platform.QuoteNeedsCliMessageId || !string.IsNullOrEmpty(message.ProviderCliMessageId));
    }

    /// <summary>Checks that a stored object is a committed image or PDF the caller may send.</summary>
    /// <param name="stored">The stored object.</param>
    /// <param name="caller">The calling member.</param>
    /// <returns><see langword="true"/> when sendable (media-read access is checked separately).</returns>
    public static bool IsSendableStoredAttachment(StorageObjectRecord stored, MemberId caller)
    {
        ArgumentNullException.ThrowIfNull(stored);

        return stored.Status == StorageObjectStatus.Committed
            && (stored.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                || string.Equals(stored.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
            && (stored.Purpose == StorageObjectPurpose.OmniMedia
                || (stored.Purpose == StorageObjectPurpose.ChatAttachment && stored.RoomId is null && stored.UploaderId == caller));
    }

    /// <summary>Whether sending the object additionally requires the caller to pass the omni-media read check.</summary>
    /// <param name="stored">The stored object.</param>
    /// <returns><see langword="true"/> for omni-media objects.</returns>
    public static bool RequiresMediaReadCheck(StorageObjectRecord stored)
    {
        ArgumentNullException.ThrowIfNull(stored);

        return stored.Purpose == StorageObjectPurpose.OmniMedia;
    }
}
