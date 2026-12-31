// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Text.MessageText;

/// <summary>
/// Normalizes and validates user-supplied or message-extracted links so only safe external schemes
/// (<c>http</c>, <c>https</c>, and <c>mailto</c>) can be opened.
/// </summary>
public static class ExternalLinkValidator
{
    /// <summary>
    /// Normalizes <paramref name="rawText"/> into an absolute <see cref="Uri"/> if its scheme is
    /// <c>http</c>, <c>https</c>, or <c>mailto</c>; returns <see langword="false"/> otherwise.
    /// </summary>
    public static bool TryNormalizeExternalUri(string? rawText, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return false;
        }

        string trimmed = TrimTrailingPunctuation(rawText.Trim());
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        string candidate = trimmed;
        if (trimmed.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            int nextDot = trimmed.IndexOf('.', 4);
            if (nextDot <= 4 || nextDot >= trimmed.Length - 1)
            {
                return false;
            }

            candidate = "https://" + trimmed;
        }
        else if (trimmed.Contains('@', StringComparison.Ordinal)
            && !trimmed.Contains("://", StringComparison.Ordinal)
            && !HasWhitespace(trimmed))
        {
            candidate = "mailto:" + trimmed;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? parsed))
        {
            return false;
        }

        if (string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(parsed.Host))
            {
                return false;
            }

            uri = parsed;
            return true;
        }

        if (string.Equals(parsed.Scheme, Uri.UriSchemeMailto, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(parsed.UserInfo)
            && !string.IsNullOrWhiteSpace(parsed.Host))
        {
            uri = parsed;
            return true;
        }

        return false;
    }

    private static string TrimTrailingPunctuation(string text)
    {
        int end = text.Length;
        while (end > 0)
        {
            char last = text[end - 1];
            if (last is '.' or ',' or ';' or ':' or '!' or '?')
            {
                end--;
                continue;
            }

            if (last == ')' && CountChar(text, ')', end) > CountChar(text, '(', end))
            {
                end--;
                continue;
            }

            break;
        }

        return end == text.Length ? text : text[..end];
    }

    private static int CountChar(string text, char target, int length)
    {
        int count = 0;
        for (int i = 0; i < length; i++)
        {
            if (text[i] == target)
            {
                count++;
            }
        }

        return count;
    }

    private static bool HasWhitespace(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                return true;
            }
        }

        return false;
    }
}
