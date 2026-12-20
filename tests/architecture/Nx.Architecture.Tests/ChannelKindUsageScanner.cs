// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;

namespace Nx.Architecture.Tests;

/// <summary>Shared detector for comparisons against a <c>ChannelKind</c> member, used by the architecture guards.</summary>
internal static class ChannelKindUsageScanner
{
    private const string Marker = "ChannelKind.";

    private static readonly string[] s_symbolBefore = ["==", "!=", "<=", ">=", "<", ">"];
    private static readonly string[] s_wordBefore = ["is", "not", "or", "and", "case"];
    private static readonly string[] s_symbolAfter = ["==", "!=", "<", ">", "=>", ".Equals("];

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
        string before = text[..index].TrimEnd();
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

        if (before.EndsWith(':') && IsPropertyPatternMember(before))
        {
            return true;
        }

        if (before.EndsWith(':'))
        {
            int lineStart = text.LastIndexOf('\n', index) + 1;
            return text.AsSpan(lineStart, index - lineStart).Contains(" ? ".AsSpan(), StringComparison.Ordinal);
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
