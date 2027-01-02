// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Nx.Contracts.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>
/// Keeps the contracts platform neutral (D15): no identifier under <c>contracts/</c> names a platform, outside
/// <c>ChannelKind</c> and the capability table. Comments and texts may name one. The platforms are the first word of each
/// member of <c>ChannelKind</c> and the name of each connector satellite.
/// </summary>
public sealed partial class ContractNeutralityGuardTests
{
    private const string Connector = "Nx.Connector.";

    // "ZaloPersonal" gives Zalo. A connector may go by the product's name, as Messenger does for a Facebook Page.
    private static readonly string[] s_platforms =
    [
        .. Enum.GetNames<ChannelKind>()
            .Select(static member => FirstWord().Match(member).Value)
            .Concat(RepositoryLayout.Projects
                .Where(static project => project.ProjectName.StartsWith(Connector, StringComparison.Ordinal))
                .Select(static project => project.ProjectName[Connector.Length..]))
            .Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    [Fact]
    public void ContractIdentifiers_NameNoPlatform()
    {
        string[] files = [.. ChannelKindUsageScanner.EnumerateSourceFiles("contracts")
            .Select(ChannelKindUsageScanner.Relative)
            .Where(static f => !f.EndsWith("/ChannelKind.cs", StringComparison.Ordinal)
                && !f.Contains("/Capabilities/", StringComparison.Ordinal))];
        Assert.Contains("contracts/Nx.Contracts.Omnichannel/Linking/QrLoginFailure.cs", files);

        string[] offenders = [.. files.SelectMany(static f => PlatformIdentifiers(RepositoryLayout.ReadText(f))
            .Select(identifier => $"{f}: {identifier}"))];

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("enum Failure { ZaloDeclined = 3 }", "ZaloDeclined")]
    [InlineData("public string facebookPageId;", "facebookPageId")]
    [InlineData("namespace Nx.Contracts.Messenger;", "Messenger")]
    [InlineData("/// <summary>Zalo said no.</summary>\n// Facebook\n/* Messenger */ int x;", null)]
    [InlineData("string a = \"Zalo \\\" Facebook\", b = @\"Messenger \"\" Zalo\", c = \"\"\"\n \"Facebook\" \n\"\"\";", null)]
    [InlineData("ChannelKind kind = ChannelKind.ZaloPersonal;", null)]
    public void Scanner_ReadsIdentifiers_NotCommentsOrTexts(string source, string? expected)
        => Assert.Equal(expected is null ? [] : [expected], PlatformIdentifiers(source));

    private static IEnumerable<string> PlatformIdentifiers(string source)
        => TokenPattern().Matches(source)
            .Select(static m => m.Groups["identifier"].Value)
            .Where(static identifier => s_platforms.Any(platform => identifier.Contains(platform, StringComparison.OrdinalIgnoreCase)));

    // Comments, texts and a member of ChannelKind are consumed whole, so that only what is left counts as an identifier.
    [GeneratedRegex(
        """//[^\n]*|/\*.*?\*/|(?<raw>"{3,}).*?\k<raw>|(?:\$@|@\$|@)"(?:""|[^"])*"|"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])+'|\bChannelKind\.\w+|(?<identifier>[A-Za-z_]\w*)""",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex TokenPattern();

    [GeneratedRegex("^[A-Z][a-z0-9]*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FirstWord();
}
