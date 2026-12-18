// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text;

namespace Nx.Application.Omnichannel;

/// <summary>
/// Pure helpers for quick-reply templates, used by server validation of quick replies and tags.
/// </summary>
public static class QuickReplyTemplateRenderer
{
    /// <summary>Variable replaced by the contact display name.</summary>
    public const string ContactName = "{{contact.name}}";

    /// <summary>Variable replaced by the last word of the contact display name.</summary>
    public const string ContactFirstName = "{{contact.first_name}}";

    /// <summary>Variable replaced by the sending agent's display name.</summary>
    public const string AgentName = "{{agent.name}}";

    /// <summary>Variable replaced by the channel account display name.</summary>
    public const string AccountName = "{{account.name}}";

    /// <summary>Minimum shortcut length.</summary>
    public const int ShortcutMinLength = 1;

    /// <summary>Maximum shortcut length.</summary>
    public const int ShortcutMaxLength = 32;

    /// <summary>Maximum body length in characters.</summary>
    public const int BodyMaxLength = 4000;

    /// <summary>Maximum attachments per quick reply.</summary>
    public const int MaxAttachments = 5;

    /// <summary>Minimum tag name length.</summary>
    public const int TagNameMinLength = 1;

    /// <summary>Maximum tag name length.</summary>
    public const int TagNameMaxLength = 40;

    /// <summary>
    /// Checks that every complete <c>{{…}}</c> token in <paramref name="body"/> is a known variable.
    /// Unbalanced braces are not tokens and are ignored.
    /// </summary>
    /// <param name="body">Template body.</param>
    /// <param name="unknownVariable">The first unknown token, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when no unknown variable is present.</returns>
    public static bool TryValidate(string body, out string? unknownVariable)
    {
        ArgumentNullException.ThrowIfNull(body);

        int index = 0;
        while (index < body.Length)
        {
            int start = body.IndexOf("{{", index, StringComparison.Ordinal);
            if (start < 0)
            {
                break;
            }

            int end = body.IndexOf("}}", start + 2, StringComparison.Ordinal);
            if (end < 0)
            {
                break;
            }

            start = body.LastIndexOf("{{", end - 1, StringComparison.Ordinal);

            string token = body[start..(end + 2)];
            if (!IsKnown(token))
            {
                unknownVariable = token;
                return false;
            }

            index = end + 2;
        }

        unknownVariable = null;
        return true;
    }

    /// <summary>
    /// Replaces known variables. Unknown variables and malformed braces are left verbatim; never throws on malformed input.
    /// </summary>
    /// <param name="body">Template body.</param>
    /// <param name="contactName">Contact display name.</param>
    /// <param name="agentName">Agent display name.</param>
    /// <param name="accountName">Channel account display name.</param>
    /// <returns>The rendered text.</returns>
    public static string Render(string body, string contactName, string agentName, string accountName)
    {
        ArgumentNullException.ThrowIfNull(body);

        if (!body.Contains("{{", StringComparison.Ordinal))
        {
            return body;
        }

        StringBuilder builder = new(body.Length + 16);
        int index = 0;
        while (index < body.Length)
        {
            int start = body.IndexOf("{{", index, StringComparison.Ordinal);
            int end = start < 0 ? -1 : body.IndexOf("}}", start + 2, StringComparison.Ordinal);
            if (start < 0 || end < 0)
            {
                _ = builder.Append(body, index, body.Length - index);
                break;
            }

            start = body.LastIndexOf("{{", end - 1, StringComparison.Ordinal);

            _ = builder.Append(body, index, start - index);
            string token = body[start..(end + 2)];
            string? value = token switch
            {
                ContactName => contactName,
                ContactFirstName => FirstName(contactName),
                AgentName => agentName,
                AccountName => accountName,
                _ => null,
            };

            _ = builder.Append(value ?? token);
            index = end + 2;
        }

        return builder.ToString();
    }

    /// <summary>Returns the last whitespace-separated word of a Vietnamese full name.</summary>
    /// <param name="fullName">Full display name.</param>
    /// <returns>The given name, or an empty string.</returns>
    public static string FirstName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return string.Empty;
        }

        ReadOnlySpan<char> span = fullName.AsSpan().Trim();
        int lastSpace = -1;
        for (int i = span.Length - 1; i >= 0; i--)
        {
            if (char.IsWhiteSpace(span[i]))
            {
                lastSpace = i;
                break;
            }
        }

        return span[(lastSpace + 1)..].ToString();
    }

    /// <summary>Folds a shortcut (trim, strip a leading slash, lower-case invariant).</summary>
    /// <param name="shortcut">Raw shortcut.</param>
    /// <returns>The folded shortcut.</returns>
    public static string FoldShortcut(string? shortcut)
    {
        string value = (shortcut ?? string.Empty).Trim();
        if (value.StartsWith('/'))
        {
            value = value[1..];
        }

        return value.ToLowerInvariant();
    }

    /// <summary>Checks that a shortcut is 1–32 characters of <c>[a-z0-9_-]</c> after folding.</summary>
    /// <param name="shortcut">Raw shortcut.</param>
    /// <returns><see langword="true"/> when valid.</returns>
    public static bool IsValidShortcut(string? shortcut)
    {
        string folded = FoldShortcut(shortcut);
        if (folded.Length is < ShortcutMinLength or > ShortcutMaxLength)
        {
            return false;
        }

        foreach (char c in folded)
        {
            bool ok = c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsKnown(string token) =>
        token is ContactName or ContactFirstName or AgentName or AccountName;
}
