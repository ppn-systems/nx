// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>
/// A key the client asks for by a literal is one of <c>Strings.resx</c>. A missing key fails nothing else: the screen
/// shows the key.
/// </summary>
public sealed partial class LocalizationKeyGuardTests
{
    [Fact]
    public void EveryLiteralKey_GivenToGetOrFormat_IsInTheResx()
    {
        HashSet<string> keys = XDocument.Load(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Core", "Resources", "Strings.resx"))
            .Root!.Elements("data")
            .Select(static data => (string)data.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);

        (string File, string Key)[] asked =
        [
            .. RepositoryLayout.SourceFiles("ui", "app")
                .SelectMany(static file => LiteralKeys(File.ReadAllText(file)).Select(key => (RepositoryLayout.Relative(file), key))),
        ];

        Assert.NotEmpty(asked);
        string[] missing = [.. asked.Where(one => !keys.Contains(one.Key)).Select(static one => $"{one.File}: {one.Key}")];
        Assert.True(missing.Length == 0, "Keys that Strings.resx does not have; add each to both resx files:\n" + string.Join('\n', missing));
    }

    [Fact]
    public void Scan_FindsEveryLiteralOfTheFirstArgument_AndNothingElse()
    {
        const string source = """
            a = _loc.Get("One");
            b = loc?.Format(
                many ? "Two" : "Three", Name("no"), "no");
            c = this.L.Get(Pick(kind, "Four")) + string.Format("no {0}", x) + _loc.Get($"no_{kind}") + _loc.Get(key);
            """;

        Assert.Equal(["One", "Two", "Three", "Four"], LiteralKeys(source));
    }

    private static IEnumerable<string> LiteralKeys(string source)
    {
        foreach (Match call in CallPattern().Matches(source))
        {
            int depth = 0;
            for (int at = call.Index + call.Length; at < source.Length; at++)
            {
                char current = source[at];
                if (current == '"')
                {
                    int end = source.IndexOf('"', at + 1);
                    // A key made at run time is no literal.
                    if (source[at - 1] != '$')
                    {
                        yield return source[(at + 1)..end];
                    }

                    at = end;
                }
                else if (current == '(')
                {
                    depth++;
                }
                else if (depth == 0 && current is ',' or ')')
                {
                    break;
                }
                else if (current == ')')
                {
                    depth--;
                }
            }
        }
    }

    // Any receiver but string, so that a new name for the localization service is scanned too.
    [GeneratedRegex(@"(?<!\bstring)\??\.(Get|Format)\(")]
    private static partial Regex CallPattern();
}
