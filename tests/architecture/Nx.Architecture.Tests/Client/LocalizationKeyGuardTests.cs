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
/// time is walked here instead, and <see cref="s_walked"/> names the test that walks it: a missing key fails nothing else,
/// the screen shows the key.
/// </summary>
public sealed partial class LocalizationKeyGuardTests
{
    // The families of composed keys, each by the text before its first hole, with the test that walks it.
    private static readonly Dictionary<string, string> s_walked = new(StringComparer.Ordinal)
    {
        // CustomerPipelinesViewModel makes it from the place in the palette.
        ["PipelineColor"] = nameof(EveryPipelineColourName_IsInBothResxFiles),
    };

    [Fact]
    public void NoLiteralKey_IsGivenToGetOrFormat()
    {
        (string File, string Text)[] sources =
        [
            .. RepositoryLayout.SourceFiles("ui", "app")
                .Select(static file => (RepositoryLayout.Relative(file), File.ReadAllText(file))),
        ];

        Assert.Contains(sources, static source => CallPattern().IsMatch(source.Text));
        string[] literal =
        [
            .. sources.SelectMany(static source => Keys(source.Text)
                .Where(static key => !key.Composed)
                .Select(key => $"{source.File}: \"{key.Text}\"")),
        ];
        Assert.True(literal.Length == 0, "A text key is written as a string. Write nameof(LocalizationService.<Key>), or read the property <Key> where the text is only read:\n" + string.Join('\n', literal));
    }

    [Fact]
    public void EveryComposedKey_HasItsWalkTestNamed()
    {
        (string File, string Family)[] composed =
        [
            .. RepositoryLayout.SourceFiles("ui", "app")
                .SelectMany(static file => Families(File.ReadAllText(file))
                    .Select(family => (RepositoryLayout.Relative(file), family))),
        ];

        string[] unnamed =
        [
            .. composed.Where(static key => !s_walked.ContainsKey(key.Family)).Select(static key => $"{key.File}: $\"{key.Family}{{…}}\""),
        ];
        Assert.True(unnamed.Length == 0, "A composed text key has no walk test. Write a test that finds every key of the family in both resx files, and name it in s_walked:\n" + string.Join('\n', unnamed));
        Assert.Empty(s_walked.Keys.Except(composed.Select(static key => key.Family), StringComparer.Ordinal));
        Assert.All(s_walked.Values, static test => Assert.True(
            typeof(LocalizationKeyGuardTests).GetMethod(test)?.IsDefined(typeof(FactAttribute), inherit: false),
            $"{test} is no test of this class."));
    }

    [Fact]
    public void EveryPipelineColourName_IsInBothResxFiles()
    {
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
            f = Get("Seven") + Format("Eight", 1) + loc.StartsWithInAnyLanguage("no", "Nine");
            g = _loc.StartsWithInAnyLanguage(Body("no"), many ? "Ten" : nameof(LocalizationService.No));
            h = loc.Get(string.Create(CultureInfo.InvariantCulture, $"Colour{index}")) + Get($"Shape{kind}");
            """;

        Assert.Equal(
            ["One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten"],
            Keys(source).Where(static key => !key.Composed).Select(static key => key.Text));
        Assert.Equal(["no_", "Colour", "Shape"], Families(source));
    }

    private static IEnumerable<string> Families(string source)
        => Keys(source).Where(static key => key.Composed).Select(static key => key.Text.Split('{')[0]);

    // Every string in the argument of a call that is its key: the second one of StartsWithInAnyLanguage, else the first.
    private static IEnumerable<(string Text, bool Composed)> Keys(string source)
    {
        foreach (Match call in CallPattern().Matches(source))
        {
            int key = call.Value.Contains("StartsWith", StringComparison.Ordinal) ? 1 : 0;
            int argument = 0;
            int depth = 0;
            for (int at = call.Index + call.Length; at < source.Length; at++)
            {
                char current = source[at];
                if (current == '"')
                {
                    int end = source.IndexOf('"', at + 1);
                    if (argument == key)
                    {
                        yield return (source[(at + 1)..end], source[at - 1] == '$');
                    }

                    at = end;
                }
                else if (current is '(' or '{')
                {
                    depth++;
                }
                else if (depth == 0 && current is ',' && argument < key)
                {
                    argument++;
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

    // Any receiver but string, so that a new name for the localization service is scanned too, and no receiver at all.
    [GeneratedRegex(@"(?<!\bstring)\??\.(Get|Format)\(|(?<![\w.])(Get|Format)\(|\bStartsWithInAnyLanguage\(")]
    private static partial Regex CallPattern();
}
