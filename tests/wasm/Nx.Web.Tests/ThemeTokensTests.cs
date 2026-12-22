// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>
/// The design tokens define a light theme in <c>:root</c> and a dark theme under <c>prefers-color-scheme</c>.
/// </summary>
public sealed class ThemeTokensTests
{
    [Fact]
    public void Css_DefinesLightAndDarkTokens()
    {
        string css = PortalAssets.ReadWwwroot("css/tokens.css");
        int darkAt = css.IndexOf("@media (prefers-color-scheme: dark)", StringComparison.Ordinal);

        Assert.True(darkAt > 0, "dark media block missing");
        string light = css[..darkAt];
        string dark = css[darkAt..];
        foreach (string token in new[] { "--bg", "--surface", "--fg", "--muted", "--line", "--accent", "--accent-fg", "--danger", "--warning", "--success", "--info" })
        {
            Assert.Matches(Regex.Escape(token) + @":\s*#", light);
            Assert.Matches(Regex.Escape(token) + @":\s*#", dark);
        }
    }

    [Fact]
    public void Css_DefinesFocusVisibleAndReducedMotion()
    {
        string css = PortalAssets.ReadWwwroot("css/components.css");

        Assert.Contains(":focus-visible", css, StringComparison.Ordinal);
        Assert.Contains("prefers-reduced-motion", css, StringComparison.Ordinal);
    }

    [Fact]
    public void Css_DefinesResponsiveBreakpointBelow900()
    {
        string css = PortalAssets.ReadWwwroot("css/layout.css");

        Assert.Contains("max-width: 899.98px", css, StringComparison.Ordinal);
        Assert.DoesNotContain("max-width: 900px", css, StringComparison.Ordinal);
    }
}
