// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text.Json;
using Nx.Infrastructure.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>Parses and validates the payload of one staged inbound event.</summary>
internal static class InboundPayloadReader
{
    /// <summary>Failure code recorded when the payload version is unknown.</summary>
    public const string UnsupportedVersionError = "unsupported_payload_version";

    /// <summary>Failure code recorded when the payload cannot be parsed or lacks a required id.</summary>
    public const string InvalidPayloadError = "invalid_payload";

    /// <summary>Returns the payload, or <see langword="null"/> and a fixed error code.</summary>
    public static InboundEventPayload? TryRead(string payloadJson, out string error)
    {
        InboundEventPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize(payloadJson, OmnichannelPayloadJsonContext.Default.InboundEventPayload);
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

        if (payload.V != InboundEventPayload.CurrentVersion)
        {
            error = UnsupportedVersionError;
            return null;
        }

        // A friend event has no provider message; one of a kind nobody knows, or of a group, is not one.
        if (payload.Friend is { } friend
            ? string.IsNullOrEmpty(payload.ThreadId) || payload.IsGroup || friend.Kind is < 1 or > 5 || friend.Actor is < 0 or > 2
            : string.IsNullOrEmpty(payload.ThreadId) || string.IsNullOrEmpty(payload.MessageId))
        {
            error = InvalidPayloadError;
            return null;
        }

        error = string.Empty;
        return payload;
    }
}
