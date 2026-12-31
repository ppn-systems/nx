// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>
/// A style of the whole app is tried on the controls its selector does not rule out by type. One that begins with
/// <c>:is(Control)</c> rules out none, so every row of every list pays for it, whatever follows.
/// </summary>
public sealed partial class ThemeSelectorGuardTests
{
    private const string Themes = "ui/Nx.UI.Components/Themes";

    [Fact]
    public void NoStyleOfTheWholeApp_BeginsWithAnUntypedSelector()
    {
        string[] files = Directory.GetFiles(Path.Combine(RepositoryLayout.Root, Themes), "*.axaml", SearchOption.AllDirectories);

        Assert.Contains(files, static file => Selectors(File.ReadAllText(file)).Any());
        Assert.Empty(files.SelectMany(static file => Untyped(File.ReadAllText(file))
            .Select(selector => $"{RepositoryLayout.Relative(file)}: {selector}")));
    }

    [Fact]
    public void TheGuard_FindsAnUntypedSelector_AlsoInAList()
    {
        const string Styles = """
            <Style Selector=":is(Control)[(behaviors|DialogBehavior.IsDialog)=True]" />
            <Style Selector="Button.send, :is(Control).any TextBlock" />
            <Style Selector="Button :is(Control)" />
            <Style Selector=":is(Button).primary" />
            """;

        Assert.Equal(
            [":is(Control)[(behaviors|DialogBehavior.IsDialog)=True]", ":is(Control).any TextBlock"],
            Untyped(Styles));
    }

    private static IEnumerable<string> Selectors(string markup)
        => SelectorAttribute().Matches(markup)
            .SelectMany(static match => match.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries));

    private static IEnumerable<string> Untyped(string markup)
        => Selectors(markup).Where(static selector => selector.StartsWith(":is(Control)", StringComparison.Ordinal));

    [GeneratedRegex("Selector=\"([^\"]*)\"")]
    private static partial Regex SelectorAttribute();
}
