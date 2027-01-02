// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Nx.Contracts.Identity.Roles;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// A permission node is written as text in <see cref="PermissionNames"/> only: a misspelt copy hides a screen or refuses a
/// command and nothing says so. A text that begins like a node is refused too, unless it belongs to another vocabulary
/// listed here.
/// </summary>
public sealed partial class PermissionNameGuardTests
{
    private const string Declaration = "contracts/Nx.Contracts.Identity/Roles/PermissionNames.cs";

    // Other vocabularies whose texts begin with an area of the nodes: where, how they begin, and what they are. No entry
    // excuses a node, or a text under a family of nodes such as "chat.message.".
    private static readonly (string PathStart, string TextStart, string Reason)[] s_otherVocabularies =
    [
        ("satellites/Nx.Connector.Zalo/", "chat.", "Zalo's message types"),
        ("wasm/Nx.Web/Components/", "staff.", "names under which the portal keeps whether a part is folded"),
        ("server/Nx.Application/Identity/DataSubjects/MemberExportWriter.cs", "profile.json", "a file of the export"),
    ];

    private static readonly string[] s_sourcePatterns = ["*.cs", "*.razor", "*.axaml"];

    private static readonly string[] s_nodes =
    [
        .. typeof(PermissionNames)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(static field => (string)field.GetRawConstantValue()!),
    ];

    // Of "chat.message.post" the family "chat.message."; of "compliance.export" the node itself.
    private static readonly string[] s_families =
    [
        .. s_nodes.Select(static node => node.Split('.') is [var area, var group, _, ..] ? area + "." + group + "." : node).Distinct(),
    ];

    private static readonly Regex s_looksLikeNode = new(
        "^(?:" + string.Join('|', s_nodes.Select(static node => node[..node.IndexOf('.', StringComparison.Ordinal)]).Distinct())
        + @")(?:\.[a-z_]+)+(?![a-z_0-9.*{])",
        RegexOptions.CultureInvariant);

    [Fact]
    public void ProductionCode_WritesNoNodeAsText()
    {
        string[] files =
        [
            .. s_sourcePatterns
                .SelectMany(static pattern => RepositoryLayout.Files(pattern, [.. RepositoryLayout.Layers]))
                .Select(RepositoryLayout.Relative)
                .Where(static file => file != Declaration),
        ];
        (string Path, string Text)[] written =
        [
            .. files.SelectMany(static file => Suspects(file, RepositoryLayout.ReadText(file)).Select(text => (file, text))),
        ];

        string[] offenders =
        [
            .. written.Where(static w => !IsOtherVocabulary(w.Path, w.Text)).Select(static w => $"{w.Path}: {w.Text}"),
        ];
        Assert.True(
            offenders.Length == 0,
            "Name the node through PermissionNames. A text of another vocabulary needs an entry with a reason in this test.\n"
            + string.Join('\n', offenders));
        Assert.All(s_otherVocabularies, entry => Assert.True(
            written.Any(w => w.Path.StartsWith(entry.PathStart, StringComparison.Ordinal)
                && w.Text.StartsWith(entry.TextStart, StringComparison.Ordinal)),
            $"Nothing under {entry.PathStart} begins with {entry.TextStart} any more; delete the entry."));
    }

    [Theory]
    [InlineData("ui/V.cs", "has(\"chat.message.post\")", true)]
    [InlineData("ui/V.cs", "has(\"Compliance.Export\")", true)]
    [InlineData("ui/V.cs", "has(\"organization.member.raed\")", true)]
    [InlineData("ui/V.cs", "has(\"compliance.exprot\")", true)]
    [InlineData("ui/V.cs", "sql = \"\"\"\n WHERE node = 'chat.message.pin'\n \"\"\";", true)]
    [InlineData("wasm/Nx.Web/Pages/P.razor", "<Can Node=\"omnichannel.report.read\" />", true)]
    [InlineData("ui/V.axaml", "<x:String>chat.mention.all</x:String>", true)]
    [InlineData("ui/V.cs", "var url = \"https://x\"; has(\"chat.message.post\");", true)]
    [InlineData("satellites/Nx.Connector.Zalo/Z.cs", "type == \"chat.photo\"", false)]
    [InlineData("satellites/Nx.Connector.Zalo/Z.cs", "has(\"chat.message.post\")", true)]
    [InlineData("wasm/Nx.Web/Components/C.razor", "<Fold Kind=\"staff.devices\" />", false)]
    [InlineData("wasm/Nx.Web/Components/C.razor", "has(\"staff.record.raed\")", true)]
    [InlineData("ui/V.cs", "has(\"staff.devices\")", true)]
    [InlineData("ui/V.cs", "// has(\"chat.message.post\")\n/* \"compliance.erase\" */", false)]
    [InlineData("wasm/Nx.Web/Pages/P.razor", "@* \"compliance.erase\" *@<!-- \"compliance.erase\" -->", false)]
    [InlineData("ui/V.cs", "grants(\"chat.*\"); starts(\"staff.record.\"); has(PermissionNames.ChatMessagePost)", false)]
    public void TheReader_RefusesANodeAndAMisspeltOne(string path, string text, bool refused)
    {
        ArgumentNullException.ThrowIfNull(path);

        Assert.Equal(refused, Suspects(path, text).Any(suspect => !IsOtherVocabulary(path, suspect)));
    }

    // The texts of a file that are a node or begin like one.
    private static IEnumerable<string> Suspects(string path, string source)
    {
        string code = path.EndsWith(".cs", StringComparison.Ordinal)
            ? CSharpSource.WithoutComments(source)
            : MarkupComment().Replace(source, " ");

        return AfterQuoteOrTag().Matches(code)
            .Select(static match => match.Value)
            .Where(static text => s_nodes.Contains(text, StringComparer.OrdinalIgnoreCase) || s_looksLikeNode.IsMatch(text));
    }

    private static bool IsOtherVocabulary(string path, string text)
        => !s_nodes.Contains(text, StringComparer.OrdinalIgnoreCase)
            && !s_families.Any(family => text.StartsWith(family, StringComparison.OrdinalIgnoreCase))
            && s_otherVocabularies.Any(entry => path.StartsWith(entry.PathStart, StringComparison.Ordinal)
                && text.StartsWith(entry.TextStart, StringComparison.Ordinal));

    // Whatever follows a quote or a tag up to the next one, without pairing them: markup and code nest quotes freely.
    [GeneratedRegex("""(?<=["'>])[^"'<\r\n]+""", RegexOptions.CultureInvariant)]
    private static partial Regex AfterQuoteOrTag();

    [GeneratedRegex(@"@\*.*?\*@|<!--.*?-->|/\*.*?\*/|(?<![^\s])//[^\r\n]*", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex MarkupComment();
}
