// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text.Json;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>Translates a versioned Zalo inbound payload (versions 1 and 2) into an <see cref="InboundMessageInput"/>.</summary>
internal static class ZaloInboundTranslator
{
    /// <summary>Prefix of the contact identity key of a group conversation, so a user identity can never be reused as a group contact.</summary>
    public const string GroupIdentityPrefix = "group:";

    /// <summary>Payload version carrying provider attachment URLs (no re-hosted media).</summary>
    public const int LegacyVersion = 1;

    /// <summary>Payload version carrying re-hosted attachments (<c>OmniMedia</c> objects, no provider URL).</summary>
    public const int MediaVersion = 2;

    /// <summary>Payload version adding <see cref="ZaloInboundPayload.Kind"/> (message, recall, reaction).</summary>
    public const int ActionVersion = 3;

    /// <summary>Failure code recorded when the payload version is unknown.</summary>
    public const string UnsupportedVersionError = "unsupported_payload_version";

    /// <summary>Failure code recorded when a version 3 payload has an empty or unknown <c>Kind</c>.</summary>
    public const string InvalidPayloadKindError = "invalid_payload_kind";

    /// <summary>Failure code recorded when the payload cannot be parsed.</summary>
    public const string InvalidPayloadError = "invalid_payload";

    /// <summary>Parses and validates one event payload; returns <see langword="null"/> and an error code on failure.</summary>
    public static ZaloInboundPayload? TryParse(InboundEventRecord inbound, out string error)
    {
        ArgumentNullException.ThrowIfNull(inbound);

        ZaloInboundPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize(inbound.PayloadJson, OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);
        }
        catch (JsonException)
        {
            error = InvalidPayloadError;
            return null;
        }

        if (payload is null)
        {
            error = InvalidPayloadError;
            return null;
        }

        if (payload.V is not (LegacyVersion or MediaVersion or ActionVersion))
        {
            error = UnsupportedVersionError;
            return null;
        }

        if (string.IsNullOrEmpty(payload.ThreadId) || string.IsNullOrEmpty(payload.MsgId))
        {
            error = InvalidPayloadError;
            return null;
        }

        // A version 3 payload must name what it is; an unlabelled one is not a shape the host understands.
        if (payload.V == ActionVersion && !IsKnownKind(payload.Kind))
        {
            error = InvalidPayloadKindError;
            return null;
        }

        if (IsAction(payload) && string.IsNullOrEmpty(payload.TargetMsgId))
        {
            error = InvalidPayloadError;
            return null;
        }

        error = string.Empty;
        return payload;
    }

    private static bool IsKnownKind(string? kind)
        => string.Equals(kind, ZaloInboundPayload.KindMessage, StringComparison.Ordinal)
           || string.Equals(kind, ZaloInboundPayload.KindRecall, StringComparison.Ordinal)
           || string.Equals(kind, ZaloInboundPayload.KindReaction, StringComparison.Ordinal);

    /// <summary>Whether a version 3 payload is a customer recall or reaction rather than a message.</summary>
    public static bool IsAction(ZaloInboundPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return payload.V == ActionVersion
            && (string.Equals(payload.Kind, ZaloInboundPayload.KindRecall, StringComparison.Ordinal)
                || string.Equals(payload.Kind, ZaloInboundPayload.KindReaction, StringComparison.Ordinal));
    }

    /// <summary>Gets the re-hosted object a version 2 payload wants attached, or <see cref="Guid.Empty"/> when there is none.</summary>
    public static Guid MediaObjectId(ZaloInboundPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (payload.V < MediaVersion || payload.Attachments is null)
        {
            return Guid.Empty;
        }

        for (int i = 0; i < payload.Attachments.Count; i++)
        {
            if (payload.Attachments[i].ObjectId != Guid.Empty)
            {
                return payload.Attachments[i].ObjectId;
            }
        }

        return Guid.Empty;
    }

    /// <summary>
    /// Maps a parsed payload to the input applied to the inbox. <paramref name="media"/> is the verified <c>OmniMedia</c>
    /// object of the organization, or <see langword="null"/> when the payload has none or it could not be verified (the placeholder
    /// body is kept then, so a missing or foreign object never produces an attachment).
    /// </summary>
    public static InboundMessageInput Build(InboundEventRecord inbound, ZaloInboundPayload payload, TimeProvider time, StorageObjectRecord? media)
    {
        ArgumentNullException.ThrowIfNull(inbound);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(time);

        // Direct threads are keyed by the peer uid; for the account's own messages UidFrom is the account itself.
        string displayName = payload.IsSelf || string.IsNullOrWhiteSpace(payload.DisplayName)
            ? payload.ThreadId
            : payload.DisplayName;

        bool isGroup = payload.IsGroup;
        if (isGroup)
        {
            // The group is the conversation's contact; the person who wrote is only a field of the message.
            // A missing title stays empty: the raw thread id is never stored as a name, and an empty name never renames a contact.
            displayName = string.IsNullOrWhiteSpace(payload.GroupName) ? string.Empty : payload.GroupName;
        }

        bool hasText = !string.IsNullOrEmpty(payload.Text);
        string body = hasText
            ? payload.Text!
            : media is null ? string.Concat("[", payload.MsgType, "]") : string.Empty;

        return new InboundMessageInput
        {
            ChannelAccountId = inbound.ChannelAccountId,
            ProviderThreadId = payload.ThreadId,
            ProviderUserId = isGroup ? string.Concat(GroupIdentityPrefix, payload.ThreadId) : payload.ThreadId,
            DisplayName = displayName,
            ProviderMessageId = payload.MsgId,
            ProviderCliMessageId = payload.CliMsgId ?? string.Empty,
            Body = body,
            SentAt = payload.TimestampMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(payload.TimestampMs) : time.GetUtcNow(),
            IsSelf = payload.IsSelf,
            AttachmentObjectId = media?.Id.Value,
            AttachmentFileName = media?.OriginalFileName ?? string.Empty,
            AttachmentContentType = media?.ContentType ?? string.Empty,
            AttachmentSizeBytes = media?.SizeBytes ?? 0,
            Kind = isGroup ? ChannelConversationKind.Group : ChannelConversationKind.Direct,
            GroupMemberCount = isGroup ? Math.Max(0, payload.GroupMemberCount) : 0,
            SenderProviderUserId = isGroup ? payload.UidFrom : string.Empty,
            SenderDisplayName = isGroup && !payload.IsSelf ? payload.DisplayName : string.Empty,
        };
    }
}
