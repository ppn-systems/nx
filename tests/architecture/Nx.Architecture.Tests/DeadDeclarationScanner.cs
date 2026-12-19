// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Nx.Architecture.Tests;

/// <summary>Text-based finder of production type and method declarations whose name appears nowhere else in the repository sources (test-only; never referenced from production code).</summary>
internal static partial class DeadDeclarationScanner
{
    private static readonly string[] s_skipAttributes = ["PacketOpcode", "JsonSerializable", "Export", "GeneratedRegex", "LoggerMessage"];

    /// <summary>Returns <c>path: Name</c> for each declaration in <paramref name="productionPaths"/> that is referenced only by its own declaration.</summary>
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

        List<(string Path, string Text)> all = [.. sources];
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach ((string _, string text) in all)
        {
            foreach (Match match in Word().Matches(text))
            {
                counts[match.Value] = counts.GetValueOrDefault(match.Value) + 1;
            }
        }

        List<string> result = [];
        foreach ((string path, string text) in all)
        {
            if (!productionPaths.Contains(path) || !path.EndsWith(".cs", StringComparison.Ordinal))
            {
                continue;
            }

            string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string? name = DeclaredName(lines, i);
                if (name is null || IsReferenced(counts, name) || HasSkipAttribute(lines, i) || allowList.ContainsKey($"{path}:{name}"))
                {
                    continue;
                }

                result.Add($"{path}: {name}");
            }
        }

        return result;
    }

    private static bool IsReferenced(Dictionary<string, int> counts, string name)
    {
        if (counts.GetValueOrDefault(name) > 1 || counts.GetValueOrDefault(name + "Command") > 0)
        {
            return true;
        }

        return name.EndsWith("Async", StringComparison.Ordinal) && counts.GetValueOrDefault(name[..^5] + "Command") > 0;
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
