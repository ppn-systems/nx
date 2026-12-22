// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Nx.Architecture.Tests;

/// <summary>Shared detector for comparisons against a <c>ChannelKind</c> member, used by the architecture guards.</summary>
internal static partial class ChannelKindUsageScanner
{
    private const string Marker = "ChannelKind.";

    private static readonly string[] s_symbolBefore = ["==", "!=", "<=", ">=", "<", ">"];
    private static readonly string[] s_wordBefore = ["is", "not", "or", "and", "case"];
    private static readonly string[] s_symbolAfter = ["==", "!=", "<", ">", "=>", ".Equals("];
    private static readonly string[] s_comparingCalls = ["Equals", "Contains", "IndexOf", "LastIndexOf", "Compare", "CompareTo"];

    // "using static ...ChannelKind;" and "using Alias = ...ChannelKind;" make every member reachable without the "ChannelKind." marker.
    [GeneratedRegex(@"^\s*(?:global\s+)?using\s+(?:static\s+[\w.]*\bChannelKind|\w+\s*=\s*[\w.]*\bChannelKind)\s*;", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex MemberImportPattern();

    /// <summary>True when any <c>ChannelKind.Member</c> in <paramref name="text"/> is compared, pattern-matched or used as a branch arm.</summary>
    public static bool HasComparison(string text)
    {
        int index = text.IndexOf(Marker, StringComparison.Ordinal);
        while (index >= 0)
        {
            int end = index + Marker.Length;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
            {
                end++;
            }

            if (IsComparison(text, index, end))
            {
                return true;
            }

            index = text.IndexOf(Marker, end, StringComparison.Ordinal);
        }

        return false;
    }

    /// <summary>True when <paramref name="text"/> imports the members of <c>ChannelKind</c> (<c>using static</c>) or aliases the enum.</summary>
    public static bool HasMemberImport(string text)
        => MemberImportPattern().IsMatch(text);

    /// <summary>Every <c>*.cs</c> file under the given repository-relative roots, excluding build output.</summary>
    public static string[] EnumerateSourceFiles(params string[] relativeRoots)
        => EnumerateFiles("*.cs", relativeRoots);

    /// <summary>Every <c>*.cs</c> and <c>*.razor</c> file of the admin portal, excluding build output.</summary>
    public static string[] EnumeratePortalFiles()
        => [.. EnumerateFiles("*.cs", "wasm/Nx.Web.ViewModels", "wasm/Nx.Web"), .. EnumerateFiles("*.razor", "wasm/Nx.Web.ViewModels", "wasm/Nx.Web")];

    /// <summary>Every file matching <paramref name="searchPattern"/> under the given repository-relative roots, excluding build output.</summary>
    public static string[] EnumerateFiles(string searchPattern, params string[] relativeRoots)
        => [.. relativeRoots
            .SelectMany(r => Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, r), searchPattern, SearchOption.AllDirectories))
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))];

    /// <summary>Repository-relative path with forward slashes.</summary>
    public static string Relative(string path)
        => Path.GetRelativePath(RepositoryLayout.Root, path).Replace('\\', '/');

    private static bool IsComparison(string text, int index, int end)
    {
        string before = StripTrailingCasts(text[..index].TrimEnd());
        string after = text[end..].TrimStart();

        foreach (string symbol in s_symbolBefore)
        {
            // A lambda or expression-bodied arrow ("=>") is not a relational operator.
            if (before.EndsWith(symbol, StringComparison.Ordinal) && !before.EndsWith("=>", StringComparison.Ordinal))
            {
                return true;
            }
        }

        foreach (string word in s_wordBefore)
        {
            if (EndsWithWord(before, word))
            {
                return true;
            }
        }

        if (before.EndsWith(".Equals(", StringComparison.Ordinal))
        {
            return true;
        }

        if (before.EndsWith('('))
        {
            string outer = before[..^1].TrimEnd();
            if (EndsWithWord(outer, "is") || EndsWithWord(outer, "or") || EndsWithWord(outer, "and"))
            {
                return true;
            }
        }

        foreach (string symbol in s_symbolAfter)
        {
            if (after.StartsWith(symbol, StringComparison.Ordinal))
            {
                return true;
            }
        }

        if (after.StartsWith("or ", StringComparison.Ordinal) || after.StartsWith("and ", StringComparison.Ordinal))
        {
            return true;
        }

        if (before.EndsWith('?'))
        {
            return true;
        }

        if (IsComparingCallArgument(before))
        {
            return true;
        }

        if (before.EndsWith(':') && IsPropertyPatternMember(before))
        {
            return true;
        }

        return before.EndsWith(':') && IsTernaryElseArm(MaskLiteralsAndComments(before));
    }

    // "flag\n    ? other\n    : ChannelKind.X": walk back over the whole expression (any number of lines) looking for the "?" that owns this ":".
    // A depth-0 "," or ";" or an unmatched opener ends the expression, which keeps the named argument "Foo(a ? b : c, kind: ChannelKind.X)" negative.
    private static bool IsTernaryElseArm(string before)
    {
        int depth = 0;
        for (int i = before.Length - 2; i >= 0; i--)
        {
            char c = before[i];
            if (c is ')' or ']' or '}')
            {
                depth++;
            }
            else if (c is '(' or '[' or '{')
            {
                if (depth == 0)
                {
                    return false;
                }

                depth--;
            }
            else if (depth == 0)
            {
                if (c is ',' or ';')
                {
                    return false;
                }

                if (c == '?' && IsStandaloneQuestionMark(before, i))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Blanks the content of string, verbatim/interpolated string, char literals and comments (same length, quotes kept) so brackets, "," and ";" inside them are not read as code.
    private static string MaskLiteralsAndComments(string text)
    {
        char[] result = text.ToCharArray();
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n')
                {
                    result[i++] = ' ';
                }
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                int stop = close < 0 ? text.Length : close + 2;
                for (; i < stop; i++)
                {
                    if (text[i] != '\n')
                    {
                        result[i] = ' ';
                    }
                }
            }
            else if (c == '"' || c == '\'')
            {
                bool verbatim = c == '"' && i > 0 && (text[i - 1] == '@' || (i > 1 && text[i - 1] == '$' && text[i - 2] == '@') || (i > 1 && text[i - 1] == '@' && text[i - 2] == '$'));
                i++;
                while (i < text.Length)
                {
                    if (text[i] == c)
                    {
                        if (verbatim && i + 1 < text.Length && text[i + 1] == c)
                        {
                            result[i++] = ' ';
                            result[i++] = ' ';
                            continue;
                        }

                        break;
                    }

                    if (!verbatim && text[i] == '\\' && i + 1 < text.Length)
                    {
                        result[i++] = ' ';
                    }

                    if (text[i] != '\n')
                    {
                        result[i] = ' ';
                    }

                    i++;
                }

                i++;
            }
            else
            {
                i++;
            }
        }

        return new string(result);
    }

    // A conditional "?" has whitespace on both sides; "??", "?.", "?[" and a nullable type "ChannelKind?" do not.
    private static bool IsStandaloneQuestionMark(string text, int i)
        => i > 0 && i + 1 < text.Length && char.IsWhiteSpace(text[i - 1]) && char.IsWhiteSpace(text[i + 1]);

    // "(short)", "(byte)", "(Nx.Contracts.Omnichannel.ChannelKind)" directly before the member: drop them so the operator behind them is seen.
    private static string StripTrailingCasts(string before)
    {
        while (before.EndsWith(')'))
        {
            int depth = 0;
            int open = -1;
            for (int i = before.Length - 1; i >= 0; i--)
            {
                if (before[i] == ')')
                {
                    depth++;
                }
                else if (before[i] == '(' && --depth == 0)
                {
                    open = i;
                    break;
                }
            }

            if (open < 0 || !IsTypeName(before.AsSpan(open + 1, before.Length - open - 2)))
            {
                return before;
            }

            // "Foo(int)" or "if (int)" is a call or a statement head, not a cast.
            string head = before[..open].TrimEnd();
            if (head.Length > 0 && (char.IsLetterOrDigit(head[^1]) || head[^1] == '_' || head[^1] == ')'))
            {
                return before;
            }

            before = head;
        }

        return before;
    }

    private static bool IsTypeName(ReadOnlySpan<char> span)
    {
        span = span.Trim();
        if (span.IsEmpty)
        {
            return false;
        }

        foreach (char c in span)
        {
            if (!(char.IsLetterOrDigit(c) || c is '_' or '.' or '?' or '<' or '>' or '[' or ']'))
            {
                return false;
            }
        }

        return true;
    }

    // "Equals(a, ChannelKind.X)" / "list.Contains(ChannelKind.X)" / "Array.IndexOf(kinds, ChannelKind.X)": the nearest unmatched "(" belongs to a comparing call.
    private static bool IsComparingCallArgument(string before)
    {
        int depth = 0;
        for (int i = before.Length - 1; i >= 0; i--)
        {
            char c = before[i];
            if (c is ')' or ']' or '}')
            {
                depth++;
            }
            else if (c is '(' or '[' or '{')
            {
                if (depth > 0)
                {
                    depth--;
                    continue;
                }

                if (c != '(')
                {
                    return false;
                }

                string head = before[..i].TrimEnd();
                foreach (string call in s_comparingCalls)
                {
                    if (EndsWithWord(head, call))
                    {
                        return true;
                    }
                }

                return false;
            }
            else if (c == ';')
            {
                return false;
            }
        }

        return false;
    }

    // "{ Kind: ChannelKind.X }" / "{ A: 1, Kind: ChannelKind.X }": the nearest unmatched opener is a brace,
    // which separates a property pattern from a named argument "Foo(kind: ChannelKind.X)".
    private static bool IsPropertyPatternMember(string before)
    {
        int depth = 0;
        for (int i = before.Length - 2; i >= 0; i--)
        {
            char c = before[i];
            if (c is ')' or ']' or '}')
            {
                depth++;
            }
            else if (c is '(' or '[' or '{')
            {
                if (depth == 0)
                {
                    return c == '{';
                }

                depth--;
            }
            else if (c == ';')
            {
                return false;
            }
        }

        return false;
    }

    private static bool EndsWithWord(string text, string word)
    {
        if (!text.EndsWith(word, StringComparison.Ordinal))
        {
            return false;
        }

        int prior = text.Length - word.Length - 1;
        return prior < 0 || !(char.IsLetterOrDigit(text[prior]) || text[prior] == '_');
    }
}
