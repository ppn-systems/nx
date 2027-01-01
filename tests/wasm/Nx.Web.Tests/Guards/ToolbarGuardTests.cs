// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests.Guards;

/// <summary>
/// A line of controls over a list is <c>ListToolbar</c> and nothing else: a page that lays out its own can put a button
/// at the height of a label instead of its field.
/// </summary>
public sealed partial class ToolbarGuardTests
{
    private const string Component = "ListToolbar.razor";
    private const string Sheet = "lists.css";

    [Fact]
    public void OnlyTheListToolbarWritesTheBar()
    {
        string[] writers = [.. PortalAssets.RazorFiles()
            .Where(static f => WritesTheBar(File.ReadAllText(f)))
            .Select(static f => Path.GetFileName(f))];

        Assert.Equal([Component], writers);
    }

    [Fact]
    public void OnlyOneSheetHasRulesForTheBar()
    {
        string[] sheets = [.. PortalAssets.WwwrootFiles("*.css")
            .Where(static f => StylesTheBar(File.ReadAllText(f)))
            .Select(static f => Path.GetFileName(f))];

        Assert.Equal([Sheet], sheets);
    }

    [Theory]
    [InlineData("""<div class="toolbar">""", true)]
    [InlineData("""<form class="toolbar crm-bar" role="search">""", true)]
    [InlineData("""<div class="card toolbar">""", true)]
    [InlineData("""<div class="toolbar@(more)">""", true)]
    [InlineData("""<div class="toolbar__end">""", false)]
    [InlineData("""<ListToolbar ButtonId="x" />""", false)]
    public void ABarWrittenByHand_IsFound(string markup, bool found)
        => Assert.Equal(found, WritesTheBar(markup));

    [Theory]
    [InlineData(".toolbar { display: flex; }", true)]
    [InlineData(".audit .toolbar > * { margin: 0; }", true)]
    [InlineData(":is(.card, .toolbar) { margin: 0; }", true)]
    [InlineData("@media (max-width: 1px) { .toolbar select { width: 100%; } }", true)]
    [InlineData(".toolbar__end { display: flex; }", false)]
    [InlineData("/* .toolbar */ .a { color: red; }", false)]
    public void ARuleForTheBar_IsFound(string css, bool found)
        => Assert.Equal(found, StylesTheBar(css));

    private static bool WritesTheBar(string markup) => BarClass().IsMatch(markup);

    private static bool StylesTheBar(string css) => BarSelector().IsMatch(Comment().Replace(css, string.Empty));

    [GeneratedRegex("""class="(?:[^"]*\s)?toolbar(?![\w-])""")]
    private static partial Regex BarClass();

    [GeneratedRegex(@"\.toolbar(?![\w-])")]
    private static partial Regex BarSelector();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();
}
