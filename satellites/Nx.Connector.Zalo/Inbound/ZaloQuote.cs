// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Text.Json;

namespace Nx.Connector.Zalo.Inbound;

/// <summary>
/// Reads which message a live frame quotes. The library has no member for it, only the raw message object, whose <c>quote</c> names the
/// quoted message in <c>globalMsgId</c> (the <c>msgId</c> that message arrived or was sent with). The quote also carries the quoted
/// text and a name: nothing but the id is read, and nothing here logs.
/// </summary>
internal static class ZaloQuote
{
    /// <summary>
    /// Gets the provider id of the quoted message, or an empty string when the frame has no usable quote. A frame that cannot be read
    /// is a frame without a quote: the message that holds it is stored either way.
    /// </summary>
    public static string ReadMessageId(string? rawJson)
    {
        // Most messages quote nothing, and their frame is not parsed a second time.
        if (rawJson is null || !rawJson.Contains("\"quote\"", StringComparison.Ordinal))
        {
            return string.Empty;
        }

        try
        {
            using JsonDocument frame = JsonDocument.Parse(rawJson);
            if (frame.RootElement.ValueKind != JsonValueKind.Object
                || !frame.RootElement.TryGetProperty("quote", out JsonElement quote)
                || quote.ValueKind != JsonValueKind.Object
                || !quote.TryGetProperty("globalMsgId", out JsonElement id))
            {
                return string.Empty;
            }

            // The web clients send ids both as numbers and as strings.
            ulong value = 0;
            bool isId = id.ValueKind == JsonValueKind.Number
                ? id.TryGetUInt64(out value)
                : id.ValueKind == JsonValueKind.String && ulong.TryParse(id.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out value);

            return isId && value != 0 ? value.ToString(CultureInfo.InvariantCulture) : string.Empty;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            // Text that is not JSON, or that has half of a surrogate pair.
            return string.Empty;
        }
    }
}
