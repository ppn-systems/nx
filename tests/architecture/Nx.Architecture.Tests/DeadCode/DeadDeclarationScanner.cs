// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Nx.Architecture.Tests.DeadCode;

/// <summary>Text-based finder of production type and method declarations whose name appears nowhere else in the repository sources (test-only; never referenced from production code).</summary>
internal static partial class DeadDeclarationScanner
{
    private static readonly string[] s_skipAttributes = ["PacketOpcode", "JsonSerializable", "Export", "GeneratedRegex", "LoggerMessage"];

    /// <summary>Returns <c>path: Name</c> for each declaration in <paramref name="productionPaths"/> that nothing outside its own declaration references (comments, XML docs and the declaration's own body do not count).</summary>
    public static IReadOnlyList<string> FindUnreferenced(
        IEnumerable<(string Path, string Text)> sources,
        IReadOnlySet<string> productionPaths,
        IReadOnlyDictionary<string, string> allowList)
    {
        foreach (KeyValuePair<string, string> entry in allowList)
        {
            if (string.IsNullOrWhiteSpace(entry.Value))
            {
                throw new ArgumentException($"Allow-list entry '{entry.Key}' needs a non-empty reason.", nameof(allowList));
            }
        }

        List<(string Path, string Text, string Code)> all = [];
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach ((string path, string raw) in sources)
        {
            string text = raw;
            string code = raw;
            if (path.EndsWith(".cs", StringComparison.Ordinal))
            {
                Strip(raw, out text, out code);
            }

            all.Add((path, text, code));
            foreach (Match match in Word().Matches(text))
            {
                counts[match.Value] = counts.GetValueOrDefault(match.Value) + 1;
            }
        }

        List<string> result = [];
        foreach ((string path, string text, string code) in all)
        {
            if (!productionPaths.Contains(path) || !path.EndsWith(".cs", StringComparison.Ordinal))
            {
                continue;
            }

            string normalizedText = text.Replace("\r\n", "\n", StringComparison.Ordinal);
            string[] lines = normalizedText.Split('\n');
            int[] lineStarts = new int[lines.Length];
            for (int i = 0, offset = 0; i < lines.Length; i++)
            {
                lineStarts[i] = offset;
                offset += lines[i].Length + 1;
            }

            string normalizedCode = code.Replace("\r\n", "\n", StringComparison.Ordinal);
            for (int i = 0; i < lines.Length; i++)
            {
                string? name = DeclaredName(lines, i);
                if (name is null || HasSkipAttribute(lines, i) || allowList.ContainsKey($"{path}:{name}"))
                {
                    continue;
                }

                int end = DeclarationEnd(normalizedCode, lineStarts[i]);
                int inside = CountWord(normalizedText.AsSpan(lineStarts[i], end - lineStarts[i]), name);
                if (!IsReferenced(counts, name, inside))
                {
                    result.Add($"{path}: {name}");
                }
            }
        }

        return result;
    }

    private static int CountWord(ReadOnlySpan<char> span, string name)
    {
        int count = 0;
        foreach (ValueMatch match in Word().EnumerateMatches(span))
        {
            if (match.Length == name.Length && span.Slice(match.Index, match.Length).SequenceEqual(name))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsReferenced(Dictionary<string, int> counts, string name, int insideOwnDeclaration)
    {
        if (counts.GetValueOrDefault(name) - insideOwnDeclaration > 0 || counts.GetValueOrDefault(name + "Command") > 0)
        {
            return true;
        }

        return name.EndsWith("Async", StringComparison.Ordinal) && counts.GetValueOrDefault(name[..^5] + "Command") > 0;
    }

    // End offset (exclusive) of the declaration that starts at <paramref name="start"/>: a matched brace body, or the terminating semicolon of an expression body or primary-constructor record.
    private static int DeclarationEnd(string code, int start)
    {
        int paren = 0;
        int brace = 0;
        bool expressionBody = false;
        for (int i = start; i < code.Length; i++)
        {
            char c = code[i];
            if (c == '(' || c == '[')
            {
                paren++;
            }
            else if (c == ')' || c == ']')
            {
                paren--;
            }
            else if (c == '=' && paren == 0 && brace == 0 && i + 1 < code.Length && code[i + 1] == '>')
            {
                expressionBody = true;
            }
            else if (c == '{')
            {
                brace++;
            }
            else if (c == '}')
            {
                brace--;
                if (brace == 0 && !expressionBody && paren == 0)
                {
                    return i + 1;
                }
            }
            else if (c == ';' && paren == 0 && brace == 0)
            {
                return i + 1;
            }
        }

        return code.Length;
    }

    // Produces a copy without comments (<paramref name="text"/>) and one that additionally blanks string/char contents (<paramref name="code"/>); newlines and offsets are preserved.
    private static void Strip(string source, out string text, out string code)
    {
        char[] t = source.ToCharArray();
        char[] c = source.ToCharArray();
        int i = 0;
        while (i < source.Length)
        {
            char ch = source[i];
            char next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (ch == '/' && next == '/')
            {
                while (i < source.Length && source[i] != '\n')
                {
                    Blank(t, c, i, blankText: true);
                    i++;
                }
            }
            else if (ch == '/' && next == '*')
            {
                while (i < source.Length && !(source[i] == '*' && i + 1 < source.Length && source[i + 1] == '/'))
                {
                    Blank(t, c, i, blankText: true);
                    i++;
                }

                for (int k = 0; k < 2 && i < source.Length; k++, i++)
                {
                    Blank(t, c, i, blankText: true);
                }
            }
            else if (ch == '"' && next == '"' && i + 2 < source.Length && source[i + 2] == '"')
            {
                int quotes = 3;
                while (i + quotes < source.Length && source[i + quotes] == '"')
                {
                    quotes++;
                }

                string close = new('"', quotes);
                int end = source.IndexOf(close, i + quotes, StringComparison.Ordinal);
                end = end < 0 ? source.Length : end + quotes;
                for (i += quotes; i < end; i++)
                {
                    Blank(t, c, i, blankText: false);
                }
            }
            else if (ch == '"' || ch == '\'')
            {
                bool verbatim = ch == '"' && i > 0 && (source[i - 1] == '@' || (i > 1 && source[i - 1] == '$' && source[i - 2] == '@') || (i > 1 && source[i - 1] == '@' && source[i - 2] == '$'));
                i++;
                while (i < source.Length)
                {
                    if (!verbatim && source[i] == '\\')
                    {
                        Blank(t, c, i, blankText: false);
                        i++;
                    }
                    else if (source[i] == ch)
                    {
                        if (verbatim && i + 1 < source.Length && source[i + 1] == '"')
                        {
                            Blank(t, c, i, blankText: false);
                            i++;
                        }
                        else
                        {
                            break;
                        }
                    }
                    else if (source[i] == '\n' && !verbatim)
                    {
                        break;
                    }

                    if (i < source.Length)
                    {
                        Blank(t, c, i, blankText: false);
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

        text = new string(t);
        code = new string(c);
    }

    private static void Blank(char[] text, char[] code, int index, bool blankText)
    {
        if (code[index] == '\n' || code[index] == '\r')
        {
            return;
        }

        code[index] = ' ';
        if (blankText)
        {
            text[index] = ' ';
        }
    }

    private static string? DeclaredName(string[] lines, int index)
    {
        string line = lines[index];
        if (line.Contains("override ", StringComparison.Ordinal)
            || line.Contains("delegate ", StringComparison.Ordinal)
            || line.Contains("operator ", StringComparison.Ordinal))
        {
            return null;
        }

        Match type = TypeDeclaration().Match(line);
        if (type.Success)
        {
            string name = type.Groups["name"].Value;
            return name.Length > 0 && IsStaticExtensionContainer(line, lines, index) ? null : name;
        }

        Match method = MethodDeclaration().Match(line);
        if (!method.Success)
        {
            return null;
        }

        string window = string.Join('\n', lines[index..Math.Min(lines.Length, index + 3)]);
        return ExtensionParameter().IsMatch(window) ? null : method.Groups["name"].Value;
    }

    private static bool IsStaticExtensionContainer(string line, string[] lines, int index)
    {
        if (!line.Contains("static ", StringComparison.Ordinal) || !line.Contains("class ", StringComparison.Ordinal))
        {
            return false;
        }

        for (int i = index + 1; i < lines.Length; i++)
        {
            if (ExtensionParameter().IsMatch(lines[i]))
            {
                return true;
            }
        }

        return false;
    }

    // Walks back over attributes, attribute arguments, comments and blank lines until the previous code statement or member ends.
    private static bool HasSkipAttribute(string[] lines, int index)
    {
        for (int i = index - 1; i >= Math.Max(0, index - 40); i--)
        {
            string trimmed = lines[i].Trim();
            bool previousMemberEnded = trimmed.Length > 0
                && !trimmed.StartsWith('[')
                && !trimmed.StartsWith("//", StringComparison.Ordinal)
                && (trimmed.EndsWith(';') || trimmed.EndsWith('}') || trimmed.EndsWith('{'));
            if (previousMemberEnded)
            {
                return false;
            }

            foreach (string attribute in s_skipAttributes)
            {
                if (trimmed.Contains(attribute, StringComparison.Ordinal) && !trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    [GeneratedRegex(@"\b[A-Za-z_]\w*\b", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex(@"^\s*(?:\[[^\]]*\]\s*)*(?:public|internal)\s+(?:(?:static|sealed|abstract|partial|readonly|unsafe|file|ref|new)\s+)*(?:class|record\s+struct|record\s+class|record|struct|interface|enum)\s+(?<name>[A-Za-z_]\w*)", RegexOptions.CultureInvariant)]
    private static partial Regex TypeDeclaration();

    [GeneratedRegex(@"^\s*(?:public|internal)\s+(?:(?:static|virtual|async|abstract|sealed|extern|unsafe|new|partial|readonly)\s+)*[\w<>\[\],.?()\s]+?\s+(?<name>[A-Za-z_]\w*)\s*(?:<[^>()]*>)?\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex MethodDeclaration();

    [GeneratedRegex(@"(?:[(,]|^)\s*this\s+[\w<>\[\],.?]+\s+\w+", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex ExtensionParameter();
}
