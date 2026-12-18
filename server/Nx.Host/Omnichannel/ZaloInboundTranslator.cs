// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text.Json;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>Translates a versioned Zalo inbound payload into an <see cref="InboundMessageInput"/>.</summary>
internal static class ZaloInboundTranslator
{
    /// <summary>The only payload schema version this host understands.</summary>
    public const int SupportedVersion = 1;

    /// <summary>Failure code recorded when the payload version is unknown.</summary>
    public const string UnsupportedVersionError = "unsupported_payload_version";

    /// <summary>Failure code recorded when the payload cannot be parsed.</summary>
    public const string InvalidPayloadError = "invalid_payload";

    /// <summary>Parses and maps one event; returns <see langword="null"/> and an error code on failure.</summary>
    public static InboundMessageInput? TryTranslate(InboundEventRecord inbound, TimeProvider time, out string error)
    {
        ArgumentNullException.ThrowIfNull(inbound);
        ArgumentNullException.ThrowIfNull(time);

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

        if (payload.V != SupportedVersion)
        {
            error = UnsupportedVersionError;
            return null;
        }

        if (string.IsNullOrEmpty(payload.ThreadId) || string.IsNullOrEmpty(payload.MsgId))
        {
            error = InvalidPayloadError;
            return null;
        }

        // Direct threads are keyed by the peer uid; for the account's own messages UidFrom is the account itself.
        string displayName = payload.IsSelf || string.IsNullOrWhiteSpace(payload.DisplayName)
            ? payload.ThreadId
            : payload.DisplayName;

        error = string.Empty;
        return new InboundMessageInput
        {
            ChannelAccountId = inbound.ChannelAccountId,
            ProviderThreadId = payload.ThreadId,
            ProviderUserId = payload.ThreadId,
            DisplayName = displayName,
            ProviderMessageId = payload.MsgId,
            Body = string.IsNullOrEmpty(payload.Text) ? string.Concat("[", payload.MsgType, "]") : payload.Text,
            SentAt = payload.TimestampMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(payload.TimestampMs) : time.GetUtcNow(),
            IsSelf = payload.IsSelf,
        };
    }
}
