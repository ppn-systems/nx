// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nx.UI.Core.Text.MessageText;

/// <summary>
/// Splits a chat message body into <see cref="MessageTextSpan"/> segments for <c>@mention</c> and URL/email highlighting.
/// </summary>
public static class MessageRichTextTokenizer
{
    /// <summary>
    /// Tokenizes <paramref name="body"/> into contiguous plain, mention, and link spans.
    /// </summary>
    public static List<MessageTextSpan> Tokenize(
        string? body,
        IReadOnlyList<string>? knownMentionNames = null)
    {
        if (string.IsNullOrEmpty(body))
        {
            return [];
        }

        List<MessageTextSpan> spans = [];
        int plainStart = 0;
        int i = 0;

        while (i < body.Length)
        {
            if (TryMatchHttpUrl(body, i, out int urlLength))
            {
                FlushPlain(spans, body, plainStart, i);
                spans.Add(new MessageTextSpan(MessageTextSpanKind.Link, body.Substring(i, urlLength)));
                i += urlLength;
                plainStart = i;
                continue;
            }

            if (TryMatchEmail(body, i, out int emailLength))
            {
                FlushPlain(spans, body, plainStart, i);
                spans.Add(new MessageTextSpan(MessageTextSpanKind.Link, body.Substring(i, emailLength)));
                i += emailLength;
                plainStart = i;
                continue;
            }

            if (body[i] == '@' && IsMentionBoundaryBefore(body, i))
            {
                int mentionLength = MatchMentionLength(body, i, knownMentionNames);
                if (mentionLength > 1)
                {
                    FlushPlain(spans, body, plainStart, i);
                    spans.Add(new MessageTextSpan(MessageTextSpanKind.Mention, body.Substring(i, mentionLength)));
                    i += mentionLength;
                    plainStart = i;
                    continue;
                }
            }

            i++;
        }

        FlushPlain(spans, body, plainStart, body.Length);
        return spans;
    }

    /// <summary>
    /// Splits plain text into its links and everything else: no styles and no mentions, so the spans read together are
    /// exactly <paramref name="body"/>.
    /// </summary>
    public static List<MessageTextSpan> TokenizeLinks(string? body)
    {
        List<MessageTextSpan> spans = [];
        if (string.IsNullOrEmpty(body))
        {
            return spans;
        }

        int plainStart = 0;
        int i = 0;
        while (i < body.Length)
        {
            if (!TryMatchHttpUrl(body, i, out int length) && !TryMatchEmail(body, i, out length))
            {
                i++;
                continue;
            }

            if (i > plainStart)
            {
                spans.Add(new MessageTextSpan(MessageTextSpanKind.Plain, body[plainStart..i]));
            }

            spans.Add(new MessageTextSpan(MessageTextSpanKind.Link, body.Substring(i, length)));
            i += length;
            plainStart = i;
        }

        if (plainStart < body.Length)
        {
            spans.Add(new MessageTextSpan(MessageTextSpanKind.Plain, body[plainStart..]));
        }

        return spans;
    }

    private static void FlushPlain(List<MessageTextSpan> spans, string body, int start, int end)
    {
        if (end <= start)
        {
            return;
        }

        string segment = body[start..end];
        int plainStart = 0;
        int i = 0;

        while (i < segment.Length)
        {
            if (TryMatchInlineStyle(segment, i, out int totalLen, out string innerText, out MessageTextStyle style))
            {
                if (i > plainStart)
                {
                    spans.Add(new MessageTextSpan(MessageTextSpanKind.Plain, segment[plainStart..i]));
                }

                spans.Add(new MessageTextSpan(MessageTextSpanKind.Plain, innerText, style));
                i += totalLen;
                plainStart = i;
                continue;
            }

            i++;
        }

        if (plainStart < segment.Length)
        {
            spans.Add(new MessageTextSpan(MessageTextSpanKind.Plain, segment[plainStart..]));
        }
    }

    private static bool TryMatchInlineStyle(
        string segment,
        int index,
        out int totalLength,
        out string innerText,
        out MessageTextStyle style)
    {
        totalLength = 0;
        innerText = string.Empty;
        style = MessageTextStyle.None;

        if (segment[index] == '`')
        {
            int close = segment.IndexOf('`', index + 1);
            if (close > index + 1)
            {
                innerText = segment[(index + 1)..close];
                totalLength = close - index + 1;
                style = MessageTextStyle.Code;
                return true;
            }

            return false;
        }

        if (index + 3 < segment.Length && segment[index] == '*' && segment[index + 1] == '*')
        {
            int close = segment.IndexOf("**", index + 2, StringComparison.Ordinal);
            if (close > index + 2)
            {
                innerText = segment[(index + 2)..close];
                totalLength = close - index + 2;
                style = MessageTextStyle.Bold;
                return true;
            }

            return false;
        }

        if (index + 3 < segment.Length && segment[index] == '_' && segment[index + 1] == '_')
        {
            int close = segment.IndexOf("__", index + 2, StringComparison.Ordinal);
            if (close > index + 2)
            {
                innerText = segment[(index + 2)..close];
                totalLength = close - index + 2;
                style = MessageTextStyle.Underline;
                return true;
            }

            return false;
        }

        if (index + 3 < segment.Length && segment[index] == '~' && segment[index + 1] == '~')
        {
            int close = segment.IndexOf("~~", index + 2, StringComparison.Ordinal);
            if (close > index + 2)
            {
                innerText = segment[(index + 2)..close];
                totalLength = close - index + 2;
                style = MessageTextStyle.Strikethrough;
                return true;
            }

            return false;
        }

        if (segment[index] == '*'
            && index + 2 < segment.Length
            && !char.IsWhiteSpace(segment[index + 1]))
        {
            int close = segment.IndexOf('*', index + 1);
            if (close > index + 1 && !char.IsWhiteSpace(segment[close - 1]))
            {
                innerText = segment[(index + 1)..close];
                totalLength = close - index + 1;
                style = MessageTextStyle.Italic;
                return true;
            }
        }

        return false;
    }

    private static bool IsMentionBoundaryBefore(string body, int index)
    {
        if (index == 0)
        {
            return true;
        }

        char prev = body[index - 1];
        return char.IsWhiteSpace(prev) || prev is '(' or '[' or '"';
    }

    private static int MatchMentionLength(
        string body,
        int atIdx,
        IReadOnlyList<string>? knownMentionNames)
    {
        int afterAt = atIdx + 1;
        if (afterAt >= body.Length)
        {
            return 0;
        }

        // 1. @all
        if (body.Length - afterAt >= 3
            && body.AsSpan(afterAt, 3).Equals("all", StringComparison.OrdinalIgnoreCase)
            && IsMentionBoundaryAfter(body, afterAt + 3))
        {
            return 4;
        }

        // 2. Longest matching known member display name
        int bestKnownLen = 0;
        if (knownMentionNames is not null)
        {
            for (int i = 0; i < knownMentionNames.Count; i++)
            {
                string name = knownMentionNames[i];
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                string trimmed = name.Trim();
                if (trimmed.Length <= bestKnownLen || body.Length - afterAt < trimmed.Length)
                {
                    continue;
                }

                if (body.AsSpan(afterAt, trimmed.Length).Equals(trimmed, StringComparison.OrdinalIgnoreCase)
                    && IsMentionBoundaryAfter(body, afterAt + trimmed.Length))
                {
                    bestKnownLen = trimmed.Length;
                }
            }
        }

        if (bestKnownLen > 0)
        {
            return 1 + bestKnownLen;
        }

        // 3. Fallback: up to 4 Title-Case words, or a single @token
        if (char.IsUpper(body[afterAt]))
        {
            int pos = afterAt;
            int words = 0;
            while (pos < body.Length && words < 4 && char.IsUpper(body[pos]))
            {
                pos++;
                while (pos < body.Length && IsWordBodyChar(body[pos]))
                {
                    pos++;
                }

                words++;
                if (pos + 1 < body.Length
                    && body[pos] == ' '
                    && char.IsUpper(body[pos + 1]))
                {
                    pos++;
                    continue;
                }

                break;
            }

            if (pos > afterAt && IsMentionBoundaryAfter(body, pos))
            {
                return pos - atIdx;
            }
        }

        if (char.IsLetterOrDigit(body[afterAt]))
        {
            int pos = afterAt + 1;
            while (pos < body.Length && (char.IsLetterOrDigit(body[pos]) || body[pos] is '_' or '.' or '-'))
            {
                pos++;
            }

            return pos - atIdx;
        }

        return 0;
    }

    private static bool IsWordBodyChar(char c)
    {
        if (char.IsLetterOrDigit(c) || c == '_')
        {
            return true;
        }

        UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
        return cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
    }

    private static bool IsMentionBoundaryAfter(string body, int index)
        => index >= body.Length || !char.IsLetterOrDigit(body[index]);

    private static bool TryMatchHttpUrl(string body, int index, out int length)
    {
        length = 0;
        if (index > 0 && !char.IsWhiteSpace(body[index - 1]) && body[index - 1] is not '(' and not '[' and not '"' and not '\'')
        {
            return false;
        }

        ReadOnlySpan<char> slice = body.AsSpan(index);
        bool isHttp = slice.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || slice.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        bool isWww = !isHttp && slice.StartsWith("www.", StringComparison.OrdinalIgnoreCase);
        if (!isHttp && !isWww)
        {
            return false;
        }

        int pos = index;
        while (pos < body.Length)
        {
            char c = body[pos];
            if (char.IsWhiteSpace(c) || c is '<' or '>' or '"' or '\'')
            {
                break;
            }

            pos++;
        }

        while (pos > index && body[pos - 1] is '.' or ',' or ';' or ':' or '!' or '?' or ')')
        {
            pos--;
        }

        length = pos - index;
        if (isWww)
        {
            int nextDot = body.IndexOf('.', index + 4);
            return length > 5 && nextDot > index + 4 && nextDot < pos - 1;
        }

        return length > 8;
    }

    private static bool TryMatchEmail(string body, int index, out int length)
    {
        length = 0;
        if (index > 0 && !char.IsWhiteSpace(body[index - 1]) && body[index - 1] is not '(' and not '[' and not '"' and not '\'')
        {
            return false;
        }

        if (!IsEmailLocalChar(body[index]))
        {
            return false;
        }

        int pos = index;
        while (pos < body.Length && IsEmailLocalChar(body[pos]))
        {
            pos++;
        }

        if (pos == index || pos >= body.Length || body[pos] != '@')
        {
            return false;
        }

        int domainStart = pos + 1;
        pos = domainStart;
        bool hasDot = false;
        int lastDot = -1;
        while (pos < body.Length && (char.IsLetterOrDigit(body[pos]) || body[pos] is '.' or '-'))
        {
            if (body[pos] == '.')
            {
                hasDot = true;
                lastDot = pos;
            }

            pos++;
        }

        while (pos > domainStart && body[pos - 1] == '.')
        {
            pos--;
        }

        if (!hasDot || lastDot <= domainStart || pos - lastDot < 3)
        {
            return false;
        }

        if (pos < body.Length && !char.IsWhiteSpace(body[pos]) && body[pos] is not ',' and not ';' and not ')' and not ']' and not '"' and not '\'')
        {
            return false;
        }

        length = pos - index;
        return length > 0;
    }

    private static bool IsEmailLocalChar(char c)
        => char.IsLetterOrDigit(c) || c is '.' or '_' or '%' or '+' or '-';
}
