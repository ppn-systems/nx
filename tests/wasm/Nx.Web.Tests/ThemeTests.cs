// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>
/// The portal's theme: <c>js/theme.js</c> run by Node (part of every build machine) against a stand-in page, and the
/// files that wire it in.
/// </summary>
public sealed partial class ThemeTests
{
    private const string SystemLight = "(prefers-color-scheme: light)";
    private const string SystemDark = "(prefers-color-scheme: dark)";

    private sealed record Page(string? Theme, string? Stored, string Light, string Dark, string[] Checked, bool[] Prevented);

    private static Page Run(string script, string? stored, bool blocked, params object[] steps)
    {
        string harness = Path.GetFullPath(Path.Combine(
            PortalAssets.WwwrootPath(string.Empty), "..", "..", "..", "tests", "wasm", "Nx.Web.Tests", "Js", "theme-harness.js"));
        ProcessStartInfo start = new("node") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(harness);
        start.ArgumentList.Add(PortalAssets.WwwrootPath(script));
        start.ArgumentList.Add(JsonSerializer.Serialize(new { stored, blocked, steps }));

        using Process node = Process.Start(start)!;
        string output = node.StandardOutput.ReadToEnd();
        string error = node.StandardError.ReadToEnd();
        node.WaitForExit();
        Assert.True(node.ExitCode == 0, error);
        using JsonDocument state = JsonDocument.Parse(output);
        JsonElement root = state.RootElement;
        return new Page(
            root.GetProperty("theme").GetString(),
            root.GetProperty("stored").GetString(),
            root.GetProperty("light").GetString()!,
            root.GetProperty("dark").GetString()!,
            [.. root.GetProperty("checked").EnumerateArray().Select(static v => v.GetString()!)],
            [.. root.GetProperty("prevented").EnumerateArray().Select(static v => v.GetBoolean())]);
    }

    private static Page Theme(string? stored, params object[] steps) => Run("js/theme.js", stored, blocked: false, steps);

    private static object Render => new { type = "render" };

    private static object Choose(string value) => new { type = "choose", value };

    private static object Stored(string? key, string? newValue) => new { type = "storage", key, newValue };

    private static void AssertFollowsSystem(Page page)
    {
        Assert.Null(page.Theme);
        Assert.Equal(SystemLight, page.Light);
        Assert.Equal(SystemDark, page.Dark);
    }

    [Fact]
    public void Load_NothingStored_FollowsTheSystem()
    {
        Page page = Theme(null, Render);

        AssertFollowsSystem(page);
        Assert.Equal(["system"], page.Checked);
    }

    [Theory]
    [InlineData("light", "all", "not all")]
    [InlineData("dark", "not all", "all")]
    public void Load_StoredChoice_IsAppliedAtOnce(string stored, string light, string dark)
    {
        Page page = Theme(stored);

        Assert.Equal(stored, page.Theme);
        Assert.Equal(light, page.Light);
        Assert.Equal(dark, page.Dark);
    }

    [Fact]
    public void Render_ChecksTheStoredChoice() => Assert.Equal(["dark"], Theme("dark", Render).Checked);

    [Theory]
    [InlineData("system")]
    [InlineData("Dark")]
    [InlineData("blue")]
    [InlineData("")]
    public void Load_AnotherStoredValue_CountsAsSystem(string stored)
    {
        Page page = Theme(stored, Render);

        AssertFollowsSystem(page);
        Assert.Equal(["system"], page.Checked);
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Choose_LightOrDark_ChangesThePageAndIsStored(string value)
    {
        Page page = Theme(null, Render, Choose(value));

        Assert.Equal(value, page.Theme);
        Assert.Equal(value, page.Stored);
        Assert.Equal([value], page.Checked);
        Assert.Equal("all", value == "light" ? page.Light : page.Dark);
    }

    [Fact]
    public void Choose_System_RemovesTheKeyAndTheAttribute()
    {
        Page page = Theme("dark", Render, Choose("system"));

        AssertFollowsSystem(page);
        Assert.Null(page.Stored);
        Assert.Equal(["system"], page.Checked);
    }

    [Fact]
    public void Change_OfAnotherControl_IsIgnored()
    {
        Page page = Theme("dark", new { type = "change-elsewhere", value = "light" });

        Assert.Equal("dark", page.Theme);
        Assert.Equal("dark", page.Stored);
    }

    [Fact]
    public void RefusedStorage_StillChangesTheThemeForThisVisit()
    {
        Page page = Run("js/theme.js", null, blocked: true, Render, Choose("dark"));

        Assert.Equal("dark", page.Theme);
        Assert.Equal(["dark"], page.Checked);
    }

    [Theory]
    [InlineData("nx.admin.theme", "light", "light")]
    [InlineData("nx.admin.theme", null, null)]
    [InlineData(null, null, null)]
    [InlineData("nx.admin.lang", "light", "dark")]
    public void SecondTab_IsFollowed(string? key, string? newValue, string? theme)
    {
        Page page = Theme("dark", Render, Stored(key, newValue));

        Assert.Equal(theme, page.Theme);
        Assert.Equal([theme ?? "system"], page.Checked);
    }

    // The menu's arrow keys would otherwise take the arrows from the group of radio buttons.
    [Fact]
    public void Menu_LeavesTheArrowKeysToRadioButtons()
    {
        Page page = Run("js/menu.js", null, blocked: false, new { type = "key", target = "radio" }, new { type = "key", target = "button" });

        Assert.Equal([false, true], page.Prevented);
    }

    // The tests below read files: this project has no component renderer. smoke.mjs proves the behaviour in a browser.
    [Fact]
    public void Index_LoadsTheScriptInTheHeadBeforeTheStyleSheets()
    {
        string html = PortalAssets.ReadWwwroot("index.html");
        int brand = html.IndexOf("<script src=\"js/brand.js\"></script>", StringComparison.Ordinal);
        int theme = html.IndexOf("<script src=\"js/theme.js\"></script>", StringComparison.Ordinal);
        int firstSheet = html.IndexOf("<link rel=\"stylesheet\"", StringComparison.Ordinal);

        Assert.True(brand > 0 && theme > brand && theme < firstSheet, "theme.js must follow brand.js and precede the style sheets.");
        foreach (string scheme in (string[])["light", "dark"])
        {
            Assert.Matches($"<meta name=\"theme-color\" content=\"#[0-9a-f]{{6}}\" data-scheme=\"{scheme}\" media=\"\\(prefers-color-scheme: {scheme}\\)\" />", html);
        }
    }

    [Fact]
    public void Chooser_IsInTheAccountMenuAndAsksTheScriptToCheckIt()
    {
        string layout = PortalAssets.ReadSource("Layout/MainLayout.razor");
        int menu = layout.IndexOf("id=\"account-popover\"", StringComparison.Ordinal);
        int chooser = layout.IndexOf("<ThemeChooser />", StringComparison.Ordinal);
        Assert.True(menu > 0 && chooser > menu && chooser < layout.IndexOf("id=\"sign-out\"", StringComparison.Ordinal));

        string component = PortalAssets.ReadSource("Components/ThemeChooser.razor");
        Assert.Equal(["system", "light", "dark"], Radio().Matches(component).Select(static m => m.Groups[1].Value));
        Assert.Contains("InvokeVoidAsync(\"nxTheme.sync\")", component, StringComparison.Ordinal);
        Assert.Contains("catch (JSException)", component, StringComparison.Ordinal);
    }

    // What session.js, theme.js and update.js keep in the browser, as the privacy page tells it.
    [Theory]
    [InlineData("session token")]
    [InlineData("trusted server key")]
    [InlineData("server address")]
    [InlineData("as a device")]
    [InlineData("chosen language")]
    [InlineData("chosen theme")]
    [InlineData("updates itself")]
    public void PrivacyPage_NamesWhatTheBrowserKeeps(string kept)
    {
        string page = PortalAssets.ReadWwwroot("privacy/index.html");
        int start = page.IndexOf("<h2 id=\"cookies-and-storage\">", StringComparison.Ordinal);
        int end = page.IndexOf("<h2 id=\"disclaimers\">", StringComparison.Ordinal);

        Assert.Contains(kept, page[start..end], StringComparison.Ordinal);
    }

    // One pill group like the language's: the radio buttons stay, unseen over their segments.
    [Fact]
    public void Chooser_IsAPillGroupThatShowsTheChoiceAndTheFocus()
    {
        string component = PortalAssets.ReadSource("Components/ThemeChooser.razor");
        string sheet = PortalAssets.ReadWwwroot("css/controls.css");

        Assert.Contains("<span class=\"segmented\">", component, StringComparison.Ordinal);
        Assert.Matches(@"\.segmented input\[type=""radio""\] \{ position: absolute; inset: 0;[^}]* opacity: 0;", sheet);
        // Chosen is an edge and the soft ground, never a shadow; the others have an unseen edge as wide.
        Assert.Matches(@"\.segmented input:checked \+ span \{ border-color: var\(--accent\); background: var\(--accent-soft\); color: var\(--link\);", sheet);
        Assert.Matches(@"\.segmented label span \{[^}]*border: 1px solid transparent;", sheet);
        Assert.Matches(@"\.segmented input:focus-visible \+ span \{[^}]*box-shadow: var\(--focus-ring\)", sheet);
        Assert.Matches(@"\.segmented button, \.segmented label span \{ min-height: 44px; \}", sheet);
    }

    [GeneratedRegex("type=\"radio\" name=\"nx-theme\" value=\"([a-z]+)\"")]
    private static partial Regex Radio();
}
