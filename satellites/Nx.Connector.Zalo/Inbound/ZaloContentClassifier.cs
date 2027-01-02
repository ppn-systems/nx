// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Nx.Connector.Zalo.Internal;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Omnichannel.Polls;
using Nx.Infrastructure.Omnichannel;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Inbound;

/// <summary>What a delivered provider message turned out to be.</summary>
internal enum ZaloContentKind
{
    Text,
    Attachment,
    Sticker,
    LinkCard,
    Call,
    Unsupported,
    SkippedHistory,

    /// <summary>Messages were recalled or deleted for both sides; <see cref="ZaloClassifiedContent.RecalledMsgIds"/> names them.</summary>
    Recall,

    /// <summary>A message was removed for the account itself only.</summary>
    Removal,

    /// <summary>A poll of a group, or something that happened to one; <see cref="ZaloClassifiedContent.Poll"/> names it.</summary>
    Poll,
}

/// <summary>
/// The decision for one message. <see cref="MsgType"/> and <see cref="Action"/> have already passed
/// <see cref="ZaloContentClassifier.SafeToken(string?)"/>.
/// </summary>
internal sealed record ZaloClassifiedContent(
    ZaloContentKind Kind,
    string? Text,
    IReadOnlyList<ZaloAttachment> Attachments,
    string MsgType,
    string Action)
{
    /// <summary>The provider ids of the recalled messages; empty when the recall names none that can be used.</summary>
    public IReadOnlyList<string> RecalledMsgIds { get; init; } = [];

    /// <summary>The poll of a <see cref="ZaloContentKind.Poll"/>; the question is <see cref="Text"/>.</summary>
    public InboundEventPoll? Poll { get; init; }
}

/// <summary>Marks content that came from the history backfill, where every non-text message carries serialised provider JSON.</summary>
internal sealed record ZaloHistoryContent(string Raw);

/// <summary>
/// Decides how a provider message is shown: text, download attachment, sticker image, link card, neutral call line, or a fixed
/// placeholder. Pure: provider content is never copied into the result except text, link-card title and link-card href.
/// </summary>
internal static class ZaloContentClassifier
{
    private const string PollType = "group.poll";
    private const string CreateAction = "create";
    private const string UndoType = "chat.undo";
    private const string DeleteType = "chat.delete";
    private const string RecalledIdName = "globalMsgId";
    private const string DeleteMarkName = "deleteMsg";
    private const string DeleteActionName = "actionType";
    private const string DeletedIdName = "globalDelMsgId";
    private const string DeletedForBoth = "1";
    private const int MaxDeletedPerEvent = 50;
    private const int MaxMsgIdLength = 20;

    private const int MaxTokenLength = 48;
    private const int MaxTitleLength = 300;
    private const int MaxHrefLength = 1000;

    private static readonly ZaloAttachment[] s_noAttachments = [];

    /// <summary>Classifies one message; the group-thread decision is the caller's.</summary>
    public static ZaloClassifiedContent Classify(ZaloMessageEvent message)
    {
        ArgumentNullException.ThrowIfNull(message);
        string msgType = message.MsgType ?? string.Empty;
        string safeType = SafeToken(msgType);
        object? content = message.Content;

        // A notice such as "the friend request was accepted" comes as a card from sender "0", which reads as the account's
        // own message: stored, it would count as the shop's answer.
        if (msgType == "chat.ecard" && message.UidFrom == "0" && !ZaloThreadTypes.IsGroup(message.ThreadType))
        {
            return new ZaloClassifiedContent(ZaloContentKind.SkippedHistory, null, s_noAttachments, safeType, string.Empty);
        }

        if (msgType == DeleteType)
        {
            return ClassifyDelete(content, safeType);
        }

        if (TryClassifyRecall(msgType, content, safeType) is { } recall)
        {
            return recall;
        }

        // A poll exists in groups only; anything else falls through and is treated as before.
        if (msgType == PollType && ZaloThreadTypes.IsGroup(message.ThreadType) && TryClassifyPoll(content, safeType) is { } poll)
        {
            return poll;
        }

        if (content is ZaloHistoryContent history)
        {
            return IsTextType(msgType)
                ? new ZaloClassifiedContent(ZaloContentKind.Text, history.Raw, s_noAttachments, safeType, string.Empty)
                : new ZaloClassifiedContent(ZaloContentKind.SkippedHistory, null, s_noAttachments, safeType, string.Empty);
        }

        if (IsTextType(msgType))
        {
            return TryReadString(content, out string? text)
                ? new ZaloClassifiedContent(ZaloContentKind.Text, text, message.Attachments ?? s_noAttachments, safeType, string.Empty)
                : MakeUnsupported(safeType, string.Empty);
        }

        return msgType switch
        {
            "chat.photo" or "chat.gif" or "chat.video.msg" or "share.file" or "chat.voice" => new ZaloClassifiedContent(
                ZaloContentKind.Attachment,
                TryReadString(content, out string? caption) ? caption : null,
                message.Attachments ?? s_noAttachments,
                safeType,
                string.Empty),
            "chat.sticker" => ClassifySticker(content, safeType),
            "chat.recommended" => ClassifyRecommended(content, safeType),
            _ when ZaloLocationParser.IsLocationMessageType(msgType) && ZaloLocationParser.TryParse(content, msgType) is { } location
                => ClassifyLocation(location, safeType),
            _ => MakeUnsupported(safeType, string.Empty),
        };
    }

    /// <summary>Returns <paramref name="value"/> when it is 1-48 characters of letters, digits, '.', '_' or '-'; otherwise "unknown".</summary>
    public static string SafeToken(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxTokenLength)
        {
            return "unknown";
        }

        foreach (char c in value)
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-';
            if (!ok)
            {
                return "unknown";
            }
        }

        return value;
    }

    // A recall is told by its type, or by the two names that the recall content of Zalo's web protocol carries. Only an object is
    // looked at for the names: a string is what a person typed. The history carries every content as a string, so there the text
    // types stay text.
    private static ZaloClassifiedContent? TryClassifyRecall(string msgType, object? content, string safeType)
    {
        bool byType = msgType == UndoType;
        bool history = content is ZaloHistoryContent;
        JsonElement body = content switch
        {
            ZaloHistoryContent entry when byType || !IsTextType(msgType) => ParseJson(entry.Raw),
            JsonElement element => element,
            JsonObject obj => ParseJson(obj.ToJsonString()),
            string raw when byType => ParseJson(raw),
            _ => default,
        };

        bool isObject = body.ValueKind == JsonValueKind.Object;
        if (!byType && !(isObject && body.TryGetProperty(DeleteMarkName, out _) && body.TryGetProperty(RecalledIdName, out _)))
        {
            return null;
        }

        string? msgId = isObject && body.TryGetProperty(RecalledIdName, out JsonElement id) ? ReadMsgId(id) : null;
        return history && msgId is null
            ? new ZaloClassifiedContent(ZaloContentKind.SkippedHistory, null, s_noAttachments, safeType, string.Empty)
            : new ZaloClassifiedContent(ZaloContentKind.Recall, null, s_noAttachments, safeType, string.Empty) { RecalledMsgIds = msgId is null ? [] : [msgId] };
    }

    // Without a usable id or question there is no card. History is applied newest first, so only the creation is taken from
    // it: an old vote would otherwise place the card.
    private static ZaloClassifiedContent? TryClassifyPoll(object? content, string safeType)
    {
        (JsonElement body, JsonElement parameters) = ZaloPollContent.Read(content);
        long pollId = ZaloPollContent.ReadPollId(body, parameters);
        string question = ZaloText.Clean(ZaloPollContent.ReadText(parameters, "question"), ChannelPollSnapshot.MaxQuestionLength);
        string? action = ZaloPollContent.ReadText(body, "action");
        bool created = action == CreateAction;
        return pollId <= 0 || question.Length == 0 || (content is ZaloHistoryContent && !created)
            ? null
            : new ZaloClassifiedContent(ZaloContentKind.Poll, question, s_noAttachments, safeType, SafeToken(action)) { Poll = new InboundEventPoll(pollId, created) };
    }

    // "chat.delete" removes a message either for the person who did it or for both sides; only the second is a recall. Its content
    // is one object or an array of them. Anything that does not say "both sides" about a usable id stays a removal.
    private static ZaloClassifiedContent ClassifyDelete(object? content, string safeType)
    {
        JsonElement body = content switch
        {
            ZaloHistoryContent entry => ParseJson(entry.Raw),
            JsonElement element => element,
            JsonNode node => ParseJson(node.ToJsonString()),
            string raw => ParseJson(raw),
            _ => default,
        };

        IEnumerable<JsonElement> entries = body.ValueKind == JsonValueKind.Array ? body.EnumerateArray() : [body];
        string[] ids = [.. entries.Select(ReadDeletedForBothId).OfType<string>().Take(MaxDeletedPerEvent)];
        ZaloContentKind kind = ids.Length > 0 ? ZaloContentKind.Recall
            : content is ZaloHistoryContent ? ZaloContentKind.SkippedHistory
            : ZaloContentKind.Removal;
        return new ZaloClassifiedContent(kind, null, s_noAttachments, safeType, string.Empty) { RecalledMsgIds = ids };
    }

    private static string? ReadDeletedForBothId(JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object
            || !entry.TryGetProperty(DeleteActionName, out JsonElement action)
            || !entry.TryGetProperty(DeletedIdName, out JsonElement id))
        {
            return null;
        }

        string? actionType = action.ValueKind == JsonValueKind.String ? action.GetString()
            : action.ValueKind == JsonValueKind.Number ? action.GetRawText()
            : null;
        return actionType == DeletedForBoth ? ReadMsgId(id) : null;
    }

    private static JsonElement ParseJson(string json)
    {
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

    // A message id is a positive whole number, sent as a number or as a string; it is compared as the text Zalo gave.
    private static string? ReadMsgId(JsonElement id)
    {
        string? text = id.ValueKind == JsonValueKind.String ? id.GetString()
            : id.ValueKind == JsonValueKind.Number ? id.GetRawText()
            : null;
        if (string.IsNullOrEmpty(text) || text.Length > MaxMsgIdLength)
        {
            return null;
        }

        bool nonZero = false;
        foreach (char c in text)
        {
            if (!char.IsAsciiDigit(c))
            {
                return null;
            }

            nonZero |= c != '0';
        }

        return nonZero ? text : null;
    }

    private static ZaloClassifiedContent ClassifyLocation(ZaloLocationInfo location, string msgType)
    {
        StringBuilder builder = new();
        string label = CleanTitle(location.Label);
        string address = CleanTitle(location.Address);
        if (label.Length > 0)
        {
            _ = builder.Append(label);
        }

        if (address.Length > 0)
        {
            if (builder.Length > 0)
            {
                _ = builder.Append('\n');
            }

            _ = builder.Append(address);
        }

        if (builder.Length > 0)
        {
            _ = builder.Append('\n');
        }

        _ = builder.Append(location.Latitude.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture));
        _ = builder.Append(", ");
        _ = builder.Append(location.Longitude.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture));

        if (ReadHttpsUrl(location.MapUrl) is { } mapUrl)
        {
            _ = builder.Append('\n');
            _ = builder.Append(mapUrl);
        }

        return new ZaloClassifiedContent(ZaloContentKind.LinkCard, builder.ToString(), s_noAttachments, msgType, string.Empty);
    }

    private static ZaloClassifiedContent MakeUnsupported(string msgType, string action)
        => new(ZaloContentKind.Unsupported, MessagePlaceholders.Unsupported, s_noAttachments, msgType, action);

    private static bool IsTextType(string msgType)
        => msgType is "" or "webchat" or "chat.text" or "text";

    private static ZaloClassifiedContent ClassifySticker(object? content, string msgType)
    {
        string? url = ReadHttpsUrl(ReadProperty(content, "thumb")) ?? ReadHttpsUrl(ReadProperty(content, "href"));
        return url is null
            ? new ZaloClassifiedContent(ZaloContentKind.Sticker, MessagePlaceholders.Sticker, s_noAttachments, msgType, string.Empty)
            : new ZaloClassifiedContent(ZaloContentKind.Sticker, null, [new ZaloAttachment(url, "sticker", "chat.sticker")], msgType, string.Empty);
    }

    private static ZaloClassifiedContent ClassifyRecommended(object? content, string msgType)
    {
        string? action = ReadProperty(content, "action");
        string safeAction = SafeToken(string.IsNullOrEmpty(action) ? null : action);
        if (string.IsNullOrEmpty(action))
        {
            return new ZaloClassifiedContent(ZaloContentKind.LinkCard, BuildLinkText(content), s_noAttachments, msgType, string.Empty);
        }

        if (action is "recommened.misscall" or "recommended.misscall")
        {
            return new ZaloClassifiedContent(ZaloContentKind.Call, MessagePlaceholders.MissedCall, s_noAttachments, msgType, safeAction);
        }

        if (action is "recommened.calltime" or "recommended.calltime")
        {
            return new ZaloClassifiedContent(ZaloContentKind.Call, MessagePlaceholders.AnsweredCall, s_noAttachments, msgType, safeAction);
        }

        return MakeUnsupported(msgType, safeAction);
    }

    private static string BuildLinkText(object? content)
    {
        string title = CleanTitle(ReadProperty(content, "title"));
        string? href = ReadHref(ReadProperty(content, "href"));
        if (title.Length > 0 && href is not null)
        {
            return title + "\n" + href;
        }

        if (title.Length > 0)
        {
            return title;
        }

        return href ?? MessagePlaceholders.Link;
    }

    private static string CleanTitle(string? title)
    {
        if (string.IsNullOrEmpty(title))
        {
            return string.Empty;
        }

        StringBuilder builder = new(title.Length);
        foreach (char c in title)
        {
            _ = builder.Append(char.IsControl(c) ? ' ' : c);
        }

        string cleaned = builder.ToString().Trim();
        return cleaned.Length > MaxTitleLength ? cleaned[..MaxTitleLength] : cleaned;
    }

    private static string? ReadHref(string? value)
        => ReadUri(value, allowHttp: true);

    private static string? ReadHttpsUrl(string? value)
        => ReadUri(value, allowHttp: false);

    private static string? ReadUri(string? value, bool allowHttp)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxHrefLength)
        {
            return null;
        }

        foreach (char c in value)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                return null;
            }
        }

        return Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttps || (allowHttp && uri.Scheme == Uri.UriSchemeHttp))
            ? uri.AbsoluteUri
            : null;
    }

    private static bool TryReadString(object? content, out string? value)
    {
        switch (content)
        {
            case string s:
                value = s;
                return true;
            case JsonElement { ValueKind: JsonValueKind.String } element:
                value = element.GetString();
                return value is not null;
            case JsonValue node when node.TryGetValue(out string? text):
                value = text;
                return true;
            default:
                value = null;
                return false;
        }
    }

    private static string? ReadProperty(object? content, string name)
        => content switch
        {
            JsonElement { ValueKind: JsonValueKind.Object } element
                when element.TryGetProperty(name, out JsonElement property) && property.ValueKind == JsonValueKind.String => property.GetString(),
            JsonObject obj when obj.TryGetPropertyValue(name, out JsonNode? node) && node is JsonValue value && value.TryGetValue(out string? text) => text,
            _ => null,
        };
}
