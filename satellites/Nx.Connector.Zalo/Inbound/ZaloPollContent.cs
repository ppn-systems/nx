// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nx.Connector.Zalo.Inbound;

/// <summary>
/// The content of a <c>group.poll</c> message: an object or a JSON string, with <c>params</c> as one of the two again. Only the
/// poll id, the question and the action are read; the names Zalo puts beside them are never read.
/// </summary>
internal static class ZaloPollContent
{
    private const string ParamsName = "params";

    /// <summary>Returns the content and its <c>params</c> as objects; either is <c>default</c> when it is not one.</summary>
    public static (JsonElement Body, JsonElement Params) Read(object? content)
    {
        JsonElement body = content switch
        {
            ZaloHistoryContent history => Parse(history.Raw),
            JsonElement { ValueKind: JsonValueKind.String } element => Parse(element.GetString()),
            JsonElement element => element,
            JsonNode node when node is JsonValue value && value.TryGetValue(out string? text) => Parse(text),
            JsonNode node => Parse(node.ToJsonString()),
            string raw => Parse(raw),
            _ => default,
        };

        if (body.ValueKind != JsonValueKind.Object)
        {
            return (default, default);
        }

        JsonElement parameters = default;
        if (body.TryGetProperty(ParamsName, out JsonElement found))
        {
            parameters = found.ValueKind == JsonValueKind.String ? Parse(found.GetString()) : found;
        }

        return (body, parameters.ValueKind == JsonValueKind.Object ? parameters : default);
    }

    /// <summary>The poll id, from <c>params</c> first and then from the content, or 0 when neither holds a usable one.</summary>
    public static long ReadPollId(JsonElement body, JsonElement parameters)
    {
        long id = ReadId(parameters);
        return id > 0 ? id : ReadId(body);
    }

    private static long ReadId(JsonElement holder)
    {
        if (holder.ValueKind != JsonValueKind.Object
            || (!holder.TryGetProperty("pollId", out JsonElement id) && !holder.TryGetProperty("poll_id", out id)))
        {
            return 0;
        }

        string? digits = id.ValueKind == JsonValueKind.String ? id.GetString()
            : id.ValueKind == JsonValueKind.Number ? id.GetRawText()
            : null;
        return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long value) && value > 0 ? value : 0;
    }

    /// <summary>The string property of an object, or <see langword="null"/>.</summary>
    public static string? ReadText(JsonElement holder, string name)
        => holder.ValueKind == JsonValueKind.Object && holder.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static JsonElement Parse(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return default;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return default;
        }
    }
}
