// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests.Guards;

/// <summary>
/// The foot of a list is <c>Pager</c> and the head that orders one is <c>SortHead</c>: a page that writes its own would
/// say it differently again.
/// </summary>
public sealed partial class PagerGuardTests
{
    [Fact]
    public void OnlyThePagerWritesAFoot()
        => Assert.Equal(["Pager.razor"], Markup().Where(static f => WritesAFoot(File.ReadAllText(f))).Select(static f => Path.GetFileName(f)));

    [Fact]
    public void OnlyOneSheetHasRulesForTheFoot()
        => Assert.Equal(["lists.css"], PortalAssets.WwwrootFiles("*.css")
            .Where(static f => StylesTheFoot(File.ReadAllText(f)))
            .Select(static f => Path.GetFileName(f)));

    [Fact]
    public void OnlyTheSortHeadWritesTheOrderOfAColumn()
        => Assert.Equal(["SortHead.razor"], Markup().Where(static f => WritesTheOrder(File.ReadAllText(f))).Select(static f => Path.GetFileName(f)));

    [Theory]
    [InlineData("""<div class="pager">""", true)]
    [InlineData("""<div class="card pager @more">""", true)]
    [InlineData("""<div class="@("pager " + more)">""", true)]
    [InlineData("""<div class="pager__tools">""", false)]
    [InlineData("""<Pager MoreText="x" />""", false)]
    public void AFootWrittenByHand_IsFound(string markup, bool found)
        => Assert.Equal(found, WritesAFoot(markup));

    [Theory]
    [InlineData(".pager { margin: 0; }", true)]
    [InlineData(".board .pager__range { margin: 0; }", true)]
    [InlineData("/* .pager */ .a { margin: 0; }", false)]
    public void ARuleForTheFoot_IsFound(string css, bool found)
        => Assert.Equal(found, StylesTheFoot(css));

    [Theory]
    [InlineData("""<th aria-sort="@Sort(x)">""", true)]
    [InlineData("""cell.setAttribute('aria-sort', 'ascending');""", true)]
    [InlineData("""<SortHead Sorted="true">""", false)]
    public void AnOrderWrittenByHand_IsFound(string markup, bool found)
        => Assert.Equal(found, WritesTheOrder(markup));

    private static System.Collections.Generic.IEnumerable<string> Markup()
        => PortalAssets.WasmSourceFiles().Where(static f => f.EndsWith(".razor", System.StringComparison.Ordinal) || f.EndsWith(".cs", System.StringComparison.Ordinal))
            .Concat(PortalAssets.WwwrootFiles("*.js")).Concat(PortalAssets.WwwrootFiles("*.html"));

    private static bool WritesAFoot(string markup) => FootClass().IsMatch(markup);

    private static bool StylesTheFoot(string css) => FootSelector().IsMatch(Comment().Replace(css, string.Empty));

    private static bool WritesTheOrder(string markup) => Order().IsMatch(markup);

    [GeneratedRegex("aria-sort")]
    private static partial Regex Order();

    [GeneratedRegex("""class="(?:@\(")?(?:[^"]*\s)?pager(?![\w-])""")]
    private static partial Regex FootClass();

    [GeneratedRegex(@"\.pager(?![a-zA-Z0-9])")]
    private static partial Regex FootSelector();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();
}
