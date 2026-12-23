// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Nx.UI.Core.Text;

/// <summary>The names the placeholders of a quick reply stand for; <see langword="null"/> or empty when the client has none.</summary>
/// <param name="ContactName">The customer of the conversation.</param>
/// <param name="AgentName">The signed-in member.</param>
/// <param name="AccountName">The channel account of the conversation.</param>
public readonly record struct QuickReplyValues(string? ContactName, string? AgentName, string? AccountName);

/// <summary>A quick reply with its names filled in.</summary>
/// <param name="Text">The text; a placeholder without a usable value is still in it.</param>
/// <param name="Missing">Each placeholder that is still in the text, once.</param>
public readonly record struct QuickReplyFill(string Text, IReadOnlyList<string> Missing);

/// <summary>
/// The placeholders of a quick reply and their replacement. The server accepts exactly these four (a test holds both sides
/// together) and stores the text as written: the client fills them in.
/// </summary>
public static class QuickReplyPlaceholders
{
    /// <summary>The customer's name.</summary>
    public const string ContactName = "{{contact.name}}";

    /// <summary>The last word of the customer's name, not counting a trailing part in brackets.</summary>
    public const string ContactFirstName = "{{contact.first_name}}";

    /// <summary>The signed-in member's name.</summary>
    public const string AgentName = "{{agent.name}}";

    /// <summary>The channel account's name.</summary>
    public const string AccountName = "{{account.name}}";

    /// <summary>All placeholders.</summary>
    public static IReadOnlyList<string> All { get; } = [ContactName, ContactFirstName, AgentName, AccountName];

    /// <summary>
    /// Replaces the placeholders of <paramref name="template"/> in one pass, so an inserted value is never searched for another one.
    /// </summary>
    /// <param name="template">The quick reply as written.</param>
    /// <param name="values">The names of the conversation the text goes into.</param>
    /// <returns>The filled text and what is left to fill in by hand.</returns>
    public static QuickReplyFill Fill(string template, QuickReplyValues values)
    {
        ArgumentNullException.ThrowIfNull(template);

        StringBuilder text = new(template.Length);
        List<string> missing = [];
        int copied = 0;
        int start = template.IndexOf("{{", StringComparison.Ordinal);
        while (start >= 0)
        {
            string? token = TokenAt(template, start);
            if (token is null)
            {
                start = template.IndexOf("{{", start + 1, StringComparison.Ordinal);
                continue;
            }

            string? value = ValueOf(token, values);
            if (value is null)
            {
                if (!missing.Contains(token))
                {
                    missing.Add(token);
                }
            }
            else
            {
                _ = text.Append(template, copied, start - copied).Append(value);
                copied = start + token.Length;
            }

            start = template.IndexOf("{{", start + token.Length, StringComparison.Ordinal);
        }

        _ = text.Append(template, copied, template.Length - copied);
        return new QuickReplyFill(text.ToString(), missing);
    }

    /// <summary>The placeholders <paramref name="text"/> contains, each once; other text in double braces is not one.</summary>
    /// <param name="text">The text to look at.</param>
    /// <returns>The placeholders, in the order of <see cref="All"/>.</returns>
    public static string[] Find(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("{{", StringComparison.Ordinal))
        {
            return [];
        }

        List<string> found = [];
        for (int i = 0; i < All.Count; i++)
        {
            if (text.Contains(All[i], StringComparison.Ordinal))
            {
                found.Add(All[i]);
            }
        }

        return [.. found];
    }

    private static string? TokenAt(string text, int start)
    {
        for (int i = 0; i < All.Count; i++)
        {
            if (string.CompareOrdinal(text, start, All[i], 0, All[i].Length) == 0)
            {
                return All[i];
            }
        }

        return null;
    }

    private static string? ValueOf(string token, QuickReplyValues values) => token switch
    {
        ContactName => Usable(values.ContactName),
        ContactFirstName => Usable(LastWord(WithoutTrailingBrackets(Usable(values.ContactName)))),
        AgentName => Usable(values.AgentName),
        _ => Usable(values.AccountName),
    };

    // What is in brackets after a name, a company for example, is a note about the person and not part of the name.
    private static string? WithoutTrailingBrackets(string? name)
    {
        string rest = name ?? string.Empty;
        while (rest.Length > 0 && rest[^1] is ')' or ']')
        {
            char close = rest[^1];
            char open = close == ')' ? '(' : '[';
            int depth = 0;
            int i = rest.Length - 1;
            for (; i >= 0; i--)
            {
                depth += rest[i] == close ? 1 : rest[i] == open ? -1 : 0;
                if (depth == 0)
                {
                    break;
                }
            }

            if (i < 0)
            {
                break;
            }

            rest = rest[..i].TrimEnd();
        }

        return rest;
    }

    private static string? LastWord(string? name)
    {
        string[] words = name?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
        return words.Length == 0 ? null : words[^1];
    }

    // A name is not a phone number, whole or masked: it has a letter, no masking mark, and its letters are not only the
    // "x" that stands for hidden digits.
    private static string? Usable(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        int digits = 0;
        bool letter = false;
        bool otherThanX = false;
        foreach (char c in name)
        {
            if (c is '*' or '•' or '●')
            {
                return null;
            }

            if (char.IsDigit(c))
            {
                digits++;
            }
            else if (char.IsLetter(c))
            {
                letter = true;
                otherThanX |= c is not ('x' or 'X');
            }
        }

        return letter && (otherThanX || digits == 0) ? name.Trim() : null;
    }
}
