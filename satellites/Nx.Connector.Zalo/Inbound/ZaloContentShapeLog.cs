// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Nx.Connector.Zalo.Internal;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Inbound;

/// <summary>
/// Optional, default-off recorder of the shape (message type, action, JSON property names) of content the classifier could not
/// show, and of polls, whose real shape is not confirmed, so real shapes can be learned from a live account. It never reads a property value.
/// </summary>
internal sealed class ZaloContentShapeLog(ILogger logger, bool enabled)
{
    private const int MaxNames = 32;

    private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly bool _enabled = enabled;

    /// <summary>Records the shape of an unclassified message; does nothing when disabled or when the content was understood.</summary>
    public void Record(ZaloMessageEvent message, ZaloClassifiedContent classified)
    {
        if (!_enabled)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(classified);
        if (classified.Kind == ZaloContentKind.Poll)
        {
            (JsonElement body, JsonElement parameters) = ZaloPollContent.Read(message.Content);
            List<string> poll = EnumerateNames(body);
            foreach (string name in parameters.ValueKind == JsonValueKind.Object ? EnumerateNames(parameters) : [])
            {
                poll.Add("params." + name);
            }

            string parameterNames = Join(poll);
            _logger.ContentShapeObserved(classified.MsgType, classified.Action, "poll", parameterNames);
            return;
        }

        if (classified.Kind is not (ZaloContentKind.Unsupported or ZaloContentKind.SkippedHistory))
        {
            return;
        }

        object? content = message.Content;
        string kind;
        string names = string.Empty;
        switch (content)
        {
            case null:
                kind = "none";
                break;
            case ZaloHistoryContent:
                kind = "history";
                break;
            case string:
                kind = "string";
                break;
            case JsonElement { ValueKind: JsonValueKind.Object } element:
                kind = "object";
                names = Join(EnumerateNames(element));
                break;
            case JsonObject obj:
                kind = "object";
                names = Join(EnumerateNames(obj));
                break;
            case JsonElement { ValueKind: JsonValueKind.String }:
            case JsonValue:
                kind = "string";
                break;
            default:
                kind = "other";
                break;
        }

        _logger.ContentShapeObserved(classified.MsgType, classified.Action, kind, names);
    }

    private static List<string> EnumerateNames(JsonElement element)
    {
        List<string> names = [];
        foreach (JsonProperty property in element.EnumerateObject())
        {
            AddName(names, property.Name);
        }

        return names;
    }

    private static List<string> EnumerateNames(JsonObject obj)
    {
        List<string> names = [];
        foreach (KeyValuePair<string, JsonNode?> property in obj)
        {
            AddName(names, property.Key);
        }

        return names;
    }

    private static void AddName(List<string> names, string name)
    {
        if (ZaloContentClassifier.SafeToken(name) == name && names.Count < MaxNames)
        {
            names.Add(name);
        }
    }

    private static string Join(List<string> names)
    {
        names.Sort(StringComparer.Ordinal);
        return string.Join(',', names);
    }
}
