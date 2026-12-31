// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Polls;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>Maps a validated inbound payload to the input applied to the inbox.</summary>
internal static class InboundMessageMapper
{
    /// <summary>Gets the first stored object the payload wants attached, or <see cref="Guid.Empty"/> when there is none.</summary>
    public static Guid MediaObjectId(InboundEventPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        for (int i = 0; i < (payload.Attachments?.Count ?? 0); i++)
        {
            if (payload.Attachments![i].ObjectId != Guid.Empty)
            {
                return payload.Attachments[i].ObjectId;
            }
        }

        return Guid.Empty;
    }

    /// <summary>Builds the input of a friend event; <paramref name="payload"/> has <see cref="InboundEventPayload.Friend"/>.</summary>
    public static InboundFriendEventInput MapFriend(Guid channelAccountId, InboundEventPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        InboundEventFriend friend = payload.Friend ?? throw new ArgumentException("The payload is no friend event.", nameof(payload));
        ChannelFriendEventKind kind = (ChannelFriendEventKind)friend.Kind;
        string body = string.Empty;
        if (kind == ChannelFriendEventKind.Requested)
        {
            body = string.IsNullOrWhiteSpace(payload.Text) ? MessagePlaceholders.FriendRequest : Cut(payload.Text);
        }

        return new InboundFriendEventInput(
            channelAccountId,
            payload.ThreadId,
            kind,
            (ChannelFriendActor)friend.Actor,
            body,
            string.IsNullOrEmpty(friend.ControlId) ? null : friend.ControlId,
            payload.TimestampMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(payload.TimestampMs) : null);
    }

    private static string Cut(string greeting)
    {
        int length = Math.Min(greeting.Length, ChannelFriendInvitePolicy.MaxGreetingChars);
        // A surrogate pair is never split.
        return length < greeting.Length && char.IsHighSurrogate(greeting[length - 1]) ? greeting[..(length - 1)] : greeting[..length];
    }

    /// <summary>
    /// Builds the input; a source URL is never copied. <paramref name="media"/> is the verified <c>OmniMedia</c> object of the
    /// organization, or <see langword="null"/> when the payload has none or it could not be verified (the placeholder body is kept
    /// then, so a missing or foreign object never produces an attachment).
    /// </summary>
    public static InboundMessageInput Map(Guid channelAccountId, InboundEventPayload payload, TimeProvider time, StorageObjectRecord? media)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(time);

        bool isGroup = payload.IsGroup;
        string displayName;
        if (isGroup)
        {
            // The group is the conversation's contact; the person who wrote is only a field of the message.
            // A missing title stays empty: the raw thread id is never stored as a name, and an empty name never renames a contact.
            displayName = string.IsNullOrWhiteSpace(payload.GroupName) ? string.Empty : payload.GroupName;
        }
        else
        {
            // The name on the account's own message is not the peer's. Empty means no name was given; only the store may
            // fall back to the thread id, and only for a new contact.
            displayName = payload.IsSelf || string.IsNullOrWhiteSpace(payload.ContactName) ? string.Empty : payload.ContactName;
        }

        string body;
        if (!string.IsNullOrEmpty(payload.Text))
        {
            body = payload.Text;
        }
        else if (media is not null)
        {
            body = string.Empty;
        }
        else
        {
            body = string.IsNullOrWhiteSpace(payload.Placeholder) ? MessagePlaceholders.Unsupported : payload.Placeholder;
        }

        return new InboundMessageInput
        {
            ChannelAccountId = channelAccountId,
            ProviderThreadId = payload.ThreadId,
            ProviderUserId = isGroup ? GroupIdentityKey.For(payload.ThreadId) : payload.ThreadId,
            DisplayName = displayName,
            ProviderMessageId = payload.MessageId,
            ProviderCliMessageId = payload.ClientMessageId ?? string.Empty,
            QuotedProviderMessageId = payload.QuotedMessageId ?? string.Empty,
            Body = body,
            SentAt = payload.TimestampMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(payload.TimestampMs) : time.GetUtcNow(),
            IsSelf = payload.IsSelf,
            AttachmentObjectId = media?.Id.Value,
            AttachmentFileName = media?.OriginalFileName ?? string.Empty,
            AttachmentContentType = media?.ContentType ?? string.Empty,
            AttachmentSizeBytes = media?.SizeBytes ?? 0,
            Kind = isGroup ? ChannelConversationKind.Group : ChannelConversationKind.Direct,
            GroupMemberCount = isGroup ? Math.Max(0, payload.GroupMemberCount) : 0,
            SenderProviderUserId = isGroup ? payload.SenderId ?? string.Empty : string.Empty,
            SenderDisplayName = isGroup && !payload.IsSelf ? payload.SenderName ?? string.Empty : string.Empty,
            Poll = isGroup && payload.Poll is { ProviderPollId: > 0 } poll ? new InboundPoll(poll.ProviderPollId, poll.Created) : null,
        };
    }
}
