// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text.Json;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>Translates a staged Messenger inbound payload into an <see cref="InboundMessageInput"/>.</summary>
internal static class MessengerInboundTranslator
{
    /// <summary>Failure code recorded when the payload version is unknown.</summary>
    public const string UnsupportedVersionError = ZaloInboundTranslator.UnsupportedVersionError;

    /// <summary>Failure code recorded when the payload kind is not a message.</summary>
    public const string InvalidPayloadKindError = ZaloInboundTranslator.InvalidPayloadKindError;

    /// <summary>Failure code recorded when the payload cannot be parsed.</summary>
    public const string InvalidPayloadError = ZaloInboundTranslator.InvalidPayloadError;

    /// <summary>Body placeholder for a message without text but with an attachment of unknown type.</summary>
    public const string AttachmentPlaceholder = "[attachment]";

    /// <summary>Body placeholder for a message with neither text nor attachment (sticker, location and so on).</summary>
    public const string MessagePlaceholder = "[message]";

    /// <summary>
    /// Returns whether the event's account accepts inbound events. Only a <c>Disabled</c> (disconnected) Page drops events;
    /// <c>NeedsRelogin</c>, <c>Degraded</c> and <c>Connecting</c> still deliver real customer messages that Meta will not
    /// redeliver, so they are kept and routed normally.
    /// </summary>
    public static bool AcceptsInbound(InboundEventRecord inbound)
    {
        ArgumentNullException.ThrowIfNull(inbound);
        return inbound.AccountState != ChannelAccountState.Disabled;
    }

    /// <summary>Parses and validates one event payload; returns <see langword="null"/> and an error code on failure.</summary>
    public static MessengerInboundPayload? TryParse(InboundEventRecord inbound, out string error)
    {
        ArgumentNullException.ThrowIfNull(inbound);

        MessengerInboundPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize(inbound.PayloadJson, OmnichannelPayloadJsonContext.Default.MessengerInboundPayload);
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

        if (payload.V != MessengerInboundPayload.Version1)
        {
            error = UnsupportedVersionError;
            return null;
        }

        if (string.IsNullOrEmpty(payload.Mid) || string.IsNullOrEmpty(payload.Psid))
        {
            error = InvalidPayloadError;
            return null;
        }

        // Only customer messages are staged; any other kind is a shape the host must not guess at.
        if (!string.Equals(payload.Kind, MessengerInboundPayload.KindMessage, StringComparison.Ordinal))
        {
            error = InvalidPayloadKindError;
            return null;
        }

        error = string.Empty;
        return payload;
    }

    /// <summary>Maps a parsed payload to the input applied to the inbox; the attachment URL is never copied.</summary>
    public static InboundMessageInput Build(InboundEventRecord inbound, MessengerInboundPayload payload, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(inbound);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(time);

        string body;
        if (!string.IsNullOrEmpty(payload.Text))
        {
            body = payload.Text;
        }
        else if (payload.Attachments is { Count: > 0 })
        {
            string type = payload.Attachments[0].Type;
            body = string.IsNullOrEmpty(type) ? AttachmentPlaceholder : string.Concat("[", type, "]");
        }
        else
        {
            body = MessagePlaceholder;
        }

        // A PSID is Page-scoped: (channel account, PSID) is the identity key, so the same PSID under two Pages stays two people.
        return new InboundMessageInput
        {
            ChannelAccountId = inbound.ChannelAccountId,
            ProviderThreadId = payload.Psid,
            ProviderUserId = payload.Psid,
            DisplayName = payload.Psid,
            ProviderMessageId = payload.Mid,
            QuotedProviderMessageId = payload.ReplyToMid ?? string.Empty,
            Body = body,
            SentAt = payload.TimestampMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(payload.TimestampMs) : time.GetUtcNow(),
            IsSelf = false,
        };
    }
}
