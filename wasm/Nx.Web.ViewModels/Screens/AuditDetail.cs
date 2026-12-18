// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// One entry of a parsed audit <c>Detail</c> document: a known key with its values, or an unknown key shown as plain text.
/// </summary>
public sealed record AuditDetailItem(string Key, bool IsKnown, IReadOnlyList<string> Values);

/// <summary>
/// Parses the JSON <c>Detail</c> of an audit entry. The result is data to be rendered as escaped text, never as markup.
/// </summary>
public static class AuditDetail
{
    private static readonly string[] s_knownKeys = ["slug", "priority", "permissions", "inherits", "roles", "fields"];
    private static readonly string[] s_hiddenKeys = ["channelAccountId"];

    /// <summary>Gets the keys rendered as labelled lists.</summary>
    public static IReadOnlyList<string> KnownKeys => s_knownKeys;

    /// <summary>Parses <paramref name="detail"/>; text that is not a JSON object yields one unknown item holding the raw text.</summary>
    public static AuditDetailItem[] Parse(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return [];
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(detail);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return [new AuditDetailItem(string.Empty, false, [detail])];
            }

            List<AuditDetailItem> items = [];
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (Array.IndexOf(s_hiddenKeys, property.Name) >= 0)
                {
                    continue;
                }

                bool known = Array.IndexOf(s_knownKeys, property.Name) >= 0;
                items.Add(new AuditDetailItem(property.Name, known, Values(property.Value)));
            }

            return [.. items];
        }
        catch (JsonException)
        {
            return [new AuditDetailItem(string.Empty, false, [detail])];
        }
    }

    private static List<string> Values(JsonElement element)
    {
        List<string> values = [];
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement child in element.EnumerateArray())
            {
                values.Add(Scalar(child));
            }
        }
        else
        {
            values.Add(Scalar(element));
        }

        return values;
    }

    private static string Scalar(JsonElement element)
        => element.ValueKind == JsonValueKind.String ? element.GetString() ?? string.Empty : element.GetRawText();
}
