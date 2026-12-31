// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Guards;

/// <summary>A page of the menu is titled with its word there, so a reader finds one name for one place.</summary>
public sealed partial class PortalTitleTests
{
    [Fact]
    public void EveryPageOfTheMenu_HasItsMenuWordAsTitle()
    {
        NavItem[] items = NavItem.For(new PermissionSet(["*", AdminPermissions.EraseMember]).Has);
        (string Name, string Text)[] pages = [.. PortalAssets.RazorFiles().Select(static f => (Path.GetFileName(f), File.ReadAllText(f)))];

        Assert.All(items, item =>
        {
            (string name, string text) = Assert.Single(pages, p => p.Text.Contains($"@page \"/{item.Href}\"", StringComparison.Ordinal));
            string title = Title().Match(text).Groups[1].Value;
            Assert.True(title == $"@L[\"{item.LabelKey}\"]", $"{name}: the title is '{title}', the menu says {item.LabelKey}");
        });
    }

    [GeneratedRegex(@"<h1[^>]*>(.*?)</h1>")]
    private static partial Regex Title();
}
