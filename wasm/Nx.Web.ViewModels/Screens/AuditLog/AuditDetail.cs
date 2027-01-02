// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.AuditLog;

/// <summary>
/// One entry of a parsed audit <c>Detail</c> document: a known key with its values, or an unknown key shown as plain
/// text. <paramref name="Before"/> holds the old values of a changed field, and <paramref name="Values"/> the new ones.
/// </summary>
public sealed record AuditDetailItem(string Key, bool IsKnown, IReadOnlyList<string> Values, IReadOnlyList<string>? Before = null);

/// <summary>
/// Parses the JSON <c>Detail</c> of an audit entry. The result is data to be rendered as escaped text, never as markup.
/// </summary>
public static class AuditDetail
{
    private static readonly string[] s_knownKeys =
    [
        "slug", "priority", "permissions", "inherits", "roles", "fields", "refusal", "requestId", "failure", "lockoutSeconds", "kind",
        "added", "removed", "roomAdded", "roomRemoved", "count", "fromSeq", "toSeq", "state", "owner", "closed",
        "reason", "minPasswordLength", "sessionIdleDays", "sessionMaxDays", "maxDevices", "storageLimitBytes", "filters",
        "row", "change", "value", "leavingDate", "termMonths", "fileId", "fileKind", "filesContract", "filesIdCardFront",
        "filesIdCardBack", "filesDegree", "filesCv", "filesDecision", "filesHealthCertificate", "filesOther",
        "reminder", "hiddenUntil", "conversationId", "messageId", "pollAct", "pollLimit",
        "sort", "placeKind", "mediaKind", "senderId", "roomId", "contactId", "fromUnixMs", "toUnixMs", "minSizeBytes", "fromDirect", "objectId",
        "objectIds", "refusedCount", "fileLimit", "sizeBytes", "channelKind", "warningVersion",
    ];
    private static readonly string[] s_hiddenKeys = ["channelAccountId"];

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
            if (document.RootElement.TryGetProperty("before", out JsonElement before)
                && document.RootElement.TryGetProperty("after", out JsonElement after))
            {
                AddChanges(items, before, after);
                AddProperties(items, document.RootElement, skipChange: true);
            }
            else
            {
                AddProperties(items, document.RootElement, skipChange: false);
            }

            return [.. items];
        }
        catch (JsonException)
        {
            return [new AuditDetailItem(string.Empty, false, [detail])];
        }
    }

    private static void AddProperties(List<AuditDetailItem> items, JsonElement root, bool skipChange)
    {
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (Array.IndexOf(s_hiddenKeys, property.Name) >= 0 || (skipChange && property.Name is "before" or "after"))
            {
                continue;
            }

            items.Add(new AuditDetailItem(property.Name, IsKnown(property.Name), Readable(property.Name, Values(property.Value))));
        }
    }

    // Two objects are compared field by field; anything else is one "before → after" line.
    private static void AddChanges(List<AuditDetailItem> items, JsonElement before, JsonElement after)
    {
        if (before.ValueKind != JsonValueKind.Object || after.ValueKind != JsonValueKind.Object)
        {
            items.Add(new AuditDetailItem(string.Empty, false, Values(after), Values(before)));
            return;
        }

        foreach (JsonProperty property in after.EnumerateObject())
        {
            if (Array.IndexOf(s_hiddenKeys, property.Name) < 0)
            {
                List<string> old = before.TryGetProperty(property.Name, out JsonElement value) ? Readable(property.Name, Values(value)) : [];
                items.Add(new AuditDetailItem(property.Name, IsKnown(property.Name), Readable(property.Name, Values(property.Value)), old));
            }
        }

        foreach (JsonProperty property in before.EnumerateObject())
        {
            if (Array.IndexOf(s_hiddenKeys, property.Name) < 0 && !after.TryGetProperty(property.Name, out _))
            {
                items.Add(new AuditDetailItem(property.Name, IsKnown(property.Name), [], Values(property.Value)));
            }
        }
    }

    // A byte count is read as a size and a time as a date; a byte count of 0 means "none" and stays as written.
    private static List<string> Readable(string key, List<string> values)
        => key switch
        {
            "storageLimitBytes" or "minSizeBytes" => values.ConvertAll(static v
                => long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out long bytes) && bytes > 0 ? ByteText.Format(bytes) : v),
            "fromUnixMs" or "toUnixMs" => values.ConvertAll(static v
                => long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out long ms) && ms <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
                    ? DateTimeOffset.FromUnixTimeMilliseconds(ms).ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)
                    : v),
            _ => values,
        };

    private static bool IsKnown(string key) => Array.IndexOf(s_knownKeys, key) >= 0;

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
