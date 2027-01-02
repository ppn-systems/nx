// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Nx.Contracts.Identity.Audit;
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
public static class AuditDetailReader
{
    // Every key has a label in both languages (Audit_Detail_<key>) or stands among the hidden ones.
    private static readonly string[] s_knownKeys =
    [
        AuditDetailKeys.Slug, AuditDetailKeys.Priority, AuditDetailKeys.Permissions, AuditDetailKeys.Inherits, AuditDetailKeys.Roles,
        AuditDetailKeys.Fields, AuditDetailKeys.Via, AuditDetailKeys.Count, AuditDetailKeys.Filters, AuditDetailKeys.State,
        AuditDetailKeys.Reason, AuditDetailKeys.Before, AuditDetailKeys.After, AuditDetailKeys.MinPasswordLength,
        AuditDetailKeys.SessionIdleDays, AuditDetailKeys.SessionMaxDays, AuditDetailKeys.MaxDevices, AuditDetailKeys.Failure,
        AuditDetailKeys.LockoutSeconds, AuditDetailKeys.Kind, AuditDetailKeys.Added, AuditDetailKeys.Removed, AuditDetailKeys.RoomAdded,
        AuditDetailKeys.RoomRemoved, AuditDetailKeys.Owner, AuditDetailKeys.Closed, AuditDetailKeys.AfterRoomId, AuditDetailKeys.BeforeSeq,
        AuditDetailKeys.Limit, AuditDetailKeys.FromSeq, AuditDetailKeys.ToSeq, AuditDetailKeys.SurvivorId, AuditDetailKeys.MergedIds,
        AuditDetailKeys.ConversationCount, AuditDetailKeys.ChannelKind, AuditDetailKeys.WarningVersion, AuditDetailKeys.ProxyId,
        AuditDetailKeys.RequestId, AuditDetailKeys.ConversationId, AuditDetailKeys.MessageId, AuditDetailKeys.PollAct,
        AuditDetailKeys.PollLimit, AuditDetailKeys.Refusal, AuditDetailKeys.Row, AuditDetailKeys.Change, AuditDetailKeys.Reminder,
        AuditDetailKeys.HiddenUntil, AuditDetailKeys.Value, AuditDetailKeys.LeavingDate, AuditDetailKeys.TermMonths, AuditDetailKeys.FileId,
        AuditDetailKeys.FileKind, AuditDetailKeys.FilesContract, AuditDetailKeys.FilesIdCardFront, AuditDetailKeys.FilesIdCardBack,
        AuditDetailKeys.FilesDegree, AuditDetailKeys.FilesCv, AuditDetailKeys.FilesDecision, AuditDetailKeys.FilesHealthCertificate,
        AuditDetailKeys.FilesOther, AuditDetailKeys.StorageLimitBytes, AuditDetailKeys.Sort, AuditDetailKeys.PlaceKind,
        AuditDetailKeys.MediaKind, AuditDetailKeys.SenderId, AuditDetailKeys.RoomId, AuditDetailKeys.ContactId, AuditDetailKeys.FromUnixMs,
        AuditDetailKeys.ToUnixMs, AuditDetailKeys.MinSizeBytes, AuditDetailKeys.FromDirect, AuditDetailKeys.ObjectId,
        AuditDetailKeys.ObjectIds, AuditDetailKeys.RefusedCount, AuditDetailKeys.SizeBytes, AuditDetailKeys.FileLimit,
    ];

    private static readonly string[] s_hiddenKeys =
    [
        // The channel account the row is about: it is the row's own target, which the sentence already speaks of.
        AuditDetailKeys.ChannelAccountId,
    ];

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
            if (document.RootElement.TryGetProperty(AuditDetailKeys.Before, out JsonElement before)
                && document.RootElement.TryGetProperty(AuditDetailKeys.After, out JsonElement after))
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
            if (Array.IndexOf(s_hiddenKeys, property.Name) >= 0 || (skipChange && property.Name is AuditDetailKeys.Before or AuditDetailKeys.After)
                || IsNothing(property.Name, property.Value))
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
            // The new value stands for the pair: its label names the one line. A term of 0 months is no term.
            items.Add(new AuditDetailItem(AuditDetailKeys.After, true, Term(after), Term(before)));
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

    private static List<string> Term(JsonElement months)
        => months.ValueKind == JsonValueKind.Number && months.GetRawText() == "0" ? [] : Values(months);

    // What stands for "none" is no line: null, an empty id, and the cursor and sequence numbers of a first or empty page.
    private static bool IsNothing(string key, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            // The server reads "from the newest" as the greatest number.
            return key switch
            {
                AuditDetailKeys.BeforeSeq => value.TryGetInt64(out long before) && before is 0 or long.MaxValue,
                AuditDetailKeys.FromSeq or AuditDetailKeys.ToSeq => value.GetRawText() == "0",
                _ => false,
            };
        }

        return value.ValueKind == JsonValueKind.Null
            || (value.ValueKind == JsonValueKind.String && value.TryGetGuid(out Guid id) && id == Guid.Empty);
    }

    // A byte count is read as a size, a time or a day as a date; a 0 means "none" and stays as written.
    private static List<string> Readable(string key, List<string> values)
        => key switch
        {
            AuditDetailKeys.StorageLimitBytes or AuditDetailKeys.MinSizeBytes => values.ConvertAll(static v
                => long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out long bytes) && bytes > 0 ? ByteText.Format(bytes) : v),
            AuditDetailKeys.FromUnixMs or AuditDetailKeys.ToUnixMs => values.ConvertAll(static v
                => long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out long ms) && ms <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
                    ? DateTimeOffset.FromUnixTimeMilliseconds(ms).ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)
                    : v),
            AuditDetailKeys.HiddenUntil or AuditDetailKeys.LeavingDate => values.ConvertAll(static v
                => DateOnly.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day)
                    ? day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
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
        else if (element.ValueKind != JsonValueKind.Null)
        {
            values.Add(Scalar(element));
        }

        return values;
    }

    private static string Scalar(JsonElement element)
        => element.ValueKind == JsonValueKind.String ? element.GetString() ?? string.Empty : element.GetRawText();
}
