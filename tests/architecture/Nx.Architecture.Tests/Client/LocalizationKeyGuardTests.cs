// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Nx.UI.Core.Rooms;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>
/// The client names a text key with <c>nameof</c>, so that a wrong key fails the build. A key that is put together at run
/// time is walked here instead: a missing key fails nothing else, the screen shows the key.
/// </summary>
public sealed partial class LocalizationKeyGuardTests
{
    [Fact]
    public void NoLiteralKey_IsGivenToGetOrFormat()
    {
        (string File, string Text)[] sources =
        [
            .. RepositoryLayout.SourceFiles("ui", "app")
                .Select(static file => (RepositoryLayout.Relative(file), File.ReadAllText(file))),
        ];

        Assert.Contains(sources, static source => CallPattern().IsMatch(source.Text));
        string[] literal = [.. sources.SelectMany(static source => LiteralKeys(source.Text).Select(key => $"{source.File}: \"{key}\""))];
        Assert.True(literal.Length == 0, "A text key is written as a string. Write nameof(LocalizationService.<Key>), or read the property <Key> where the text is only read:\n" + string.Join('\n', literal));
    }

    [Fact]
    public void EveryPipelineColourName_IsInBothResxFiles()
    {
        // The one key that is composed: CustomerPipelinesViewModel makes it from the place in the palette.
        string[] wanted = [.. Enumerable.Range(0, LabelPalette.Stored.Count).Select(static index => $"PipelineColor{index}")];

        Assert.NotEmpty(wanted);
        foreach (string file in (string[])["Strings.resx", "Strings.en.resx"])
        {
            HashSet<string> keys = XDocument.Load(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Core", "Resources", file))
                .Root!.Elements("data")
                .Select(static data => (string)data.Attribute("name")!)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Empty(wanted.Where(key => !keys.Contains(key)).Select(key => $"{file}: {key}"));
        }
    }

    [Fact]
    public void Scan_FindsEveryLiteralOfTheFirstArgument_AndNothingElse()
    {
        const string source = """
            a = _loc.Get("One");
            b = loc?.Format(
                many ? "Two" : "Three", Name("no"), "no");
            c = this.L.Get(Pick(kind, "Four")) + string.Format("no {0}", x) + _loc.Get($"no_{kind}") + _loc.Get(key);
            d = loc.Get(kind switch { A => nameof(LocalizationService.No), B => "Five", _ => "Six" });
            e = loc.Format(nameof(LocalizationService.No), "no");
            """;

        Assert.Equal(["One", "Two", "Three", "Four", "Five", "Six"], LiteralKeys(source));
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
                    // A composed key is no literal; its family is walked by a test of its own.
                    if (source[at - 1] != '$')
                    {
                        yield return source[(at + 1)..end];
                    }

                    at = end;
                }
                else if (current is '(' or '{')
                {
                    depth++;
                }
                else if (depth == 0 && current is ',' or ')')
                {
                    break;
                }
                else if (current is ')' or '}')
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
