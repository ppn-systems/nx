// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.MessageText;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>Everything the tokens of one body are made from; the same key gives the same tokens.</summary>
internal readonly record struct BodyTokensKey(string Body, string Names, bool MentionAll, bool IsInternalRoom);

/// <summary>
/// Produces the rich-text spans of one message. Internal rooms highlight only structured mentions
/// (<see cref="ChatMessageItem.MentionedMemberIds"/> resolved through the member directory, plus <c>@all</c> when
/// <see cref="ChatMessageItem.MentionAll"/>); omnichannel rooms keep the legacy heuristic tokenizer.
/// </summary>
internal static class MentionSpanResolver
{
    /// <summary>Maps member ids to display names for the active room, including the signed-in account.</summary>
    public static IReadOnlyDictionary<Guid, string> BuildDirectory(
        IReadOnlyList<ConversationMemberItem> members,
        Guid selfId,
        string selfDisplayName)
    {
        Dictionary<Guid, string> map = new(members.Count + 1);
        for (int i = 0; i < members.Count; i++)
        {
            ConversationMemberItem m = members[i];
            if (m.MemberId != Guid.Empty && !string.IsNullOrWhiteSpace(m.DisplayName))
            {
                map[m.MemberId] = m.DisplayName;
            }
        }

        if (selfId != Guid.Empty && !string.IsNullOrWhiteSpace(selfDisplayName))
        {
            map[selfId] = selfDisplayName;
        }

        return map;
    }

    /// <summary>The names a message's tokens depend on: those it mentions, or every member's in a customer conversation.</summary>
    public static IReadOnlyList<string> NamesOf(
        ChatMessageItem msg,
        IReadOnlyDictionary<Guid, string> directory)
    {
        List<string> structured = [];
        for (int i = 0; i < msg.MentionedMemberIds.Count; i++)
        {
            if (directory.TryGetValue(msg.MentionedMemberIds[i], out string? name))
            {
                structured.Add(name.Trim());
            }
        }

        return structured;
    }

    public static IReadOnlyList<MessageTextSpan> Tokenize(BodyTokensKey key)
    {
        string body = key.Body;
        IReadOnlyList<string> names = key.Names.Length == 0 ? [] : key.Names.Split('\n');
        if (!key.IsInternalRoom)
        {
            return MessageRichTextTokenizer.Tokenize(body, names);
        }

        // The legacy tokenizer is only used for URL/e-mail spans; mention spans are re-scanned structurally.
        List<MessageTextSpan> legacy = MessageRichTextTokenizer.Tokenize(body, null);
        List<MessageTextSpan> result = [];
        int offset = 0;
        for (int s = 0; s < legacy.Count; s++)
        {
            MessageTextSpan span = legacy[s];
            int end = offset + span.Text.Length;
            if (span.Kind == MessageTextSpanKind.Link)
            {
                result.Add(span);
            }
            else
            {
                ScanText(body, offset, end, names, key.MentionAll, result);
            }

            offset = end;
        }

        return result;
    }

    /// <summary>A mention starts at <c>@</c> preceded by start-of-text, whitespace, <c>(</c>, <c>[</c> or <c>"</c>.</summary>
    public static bool IsBoundaryBefore(string body, int index)
    {
        if (index == 0)
        {
            return true;
        }

        char prev = body[index - 1];
        return char.IsWhiteSpace(prev) || prev is '(' or '[' or '"';
    }

    /// <summary>A mention ends at end-of-text or before a non-letter-or-digit.</summary>
    public static bool IsBoundaryAfter(string body, int index)
        => index >= body.Length || !char.IsLetterOrDigit(body[index]);

    /// <summary>Whether <paramref name="body"/> has <c>@all</c> at <paramref name="atIndex"/> under the boundary rule.</summary>
    public static bool IsAllToken(string body, int atIndex)
        => IsBoundaryBefore(body, atIndex)
            && body.Length - atIndex >= 4
            && body.AsSpan(atIndex + 1, 3).Equals("all", StringComparison.OrdinalIgnoreCase)
            && IsBoundaryAfter(body, atIndex + 4);

    /// <summary>Length (excluding the <c>@</c>) of the longest name in <paramref name="names"/> matching at <paramref name="atIndex"/>, or 0.</summary>
    public static int MatchNameLength(string body, int atIndex, IReadOnlyList<string> names)
    {
        if (!IsBoundaryBefore(body, atIndex))
        {
            return 0;
        }

        int best = 0;
        int after = atIndex + 1;
        for (int i = 0; i < names.Count; i++)
        {
            string name = names[i];
            if (name.Length <= best || body.Length - after < name.Length)
            {
                continue;
            }

            if (body.AsSpan(after, name.Length).Equals(name, StringComparison.OrdinalIgnoreCase)
                && IsBoundaryAfter(body, after + name.Length))
            {
                best = name.Length;
            }
        }

        return best;
    }

    private static void ScanText(
        string body,
        int start,
        int end,
        IReadOnlyList<string> names,
        bool allowAll,
        List<MessageTextSpan> result)
    {
        int plainStart = start;
        int i = start;
        while (i < end)
        {
            if (body[i] == '@')
            {
                int len = 0;
                int nameLen = MatchNameLength(body, i, names);
                if (nameLen > 0)
                {
                    len = 1 + nameLen;
                }
                else if (allowAll && IsAllToken(body, i))
                {
                    len = 4;
                }

                if (len > 0 && i + len <= end)
                {
                    if (i > plainStart)
                    {
                        result.Add(new MessageTextSpan(MessageTextSpanKind.Plain, body[plainStart..i]));
                    }

                    result.Add(new MessageTextSpan(MessageTextSpanKind.Mention, body[i..(i + len)]));
                    i += len;
                    plainStart = i;
                    continue;
                }
            }

            i++;
        }

        if (end > plainStart)
        {
            result.Add(new MessageTextSpan(MessageTextSpanKind.Plain, body[plainStart..end]));
        }
    }
}
