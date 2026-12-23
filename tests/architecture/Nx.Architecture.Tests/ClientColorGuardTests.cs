// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// The chat client takes its colours from the theme keys, so that both themes and their contrast test cover every screen.
/// A colour that must stay fixed is named below with its reason: a new one anywhere else fails here.
/// </summary>
public sealed partial class ClientColorGuardTests
{
    private const string Theme = "ui/Nx.UI.Components/Themes/ThemeResources.axaml";

    /// <summary>Keys of the theme file that are the same in both themes.</summary>
    private static readonly (string Prefix, string Reason)[] s_fixedKeys =
    [
        ("Nx.LabelColor", "the label colours a member chooses; the server stores them"),
        ("Nx.FileBadge", "file types are recognised by their colour"),
        ("Nx.Avatar", "avatar colours identify a person or a room"),
        ("Nx.ZaloBadge", "platform colour"),
        ("Nx.MessengerBadge", "platform colour"),
        ("Nx.TextOnColor", "white text on the avatar, file type and platform colours"),
        ("Nx.MediaScrim", "a dark veil over pictures and video, whatever the theme"),
        ("Nx.Preview", "the theme choices in the settings show each look whichever theme is on"),
    ];

    /// <summary>Files that hold colours of their own, with exactly those colours.</summary>
    private static readonly Dictionary<string, (string Reason, string Colors)> s_fixedFiles = new(StringComparer.Ordinal)
    {
        ["ui/Nx.UI.Components/Controls/AvatarBadgeControl.axaml.cs"] = (
            "avatar colours, the fallback for Nx.Avatar0..5",
            "#047857 #0F766E #2563EB #2B6CB0 #4338CA #6D28D9 #B45309 #BE123C #C2410C #DB2777 #E11D48"),
        ["ui/Nx.UI.Components/Controls/FileTypeBadgeControl.axaml"] = (
            "the folded corner drawn on a file type colour",
            "#44FFFFFF"),
        ["ui/Nx.UI.Components/Controls/FileTypeBadgeControl.axaml.cs"] = (
            "file type colours, the fallback for Nx.FileBadge0..7",
            "#0369A1 #0F766E #15803D #1F6BB8 #4B5563 #7C3AED #B45309 #C62F31"),
        ["ui/Nx.UI.Components/Controls/LabelTagIconControl.axaml.cs"] = (
            "label colours, the fallback for Nx.LabelColor0..7",
            "#00BFA5 #1E88E5 #3949AB #43A047 #8E24AA #D81B60 #E53935 #FB8C00"),
        ["ui/Nx.UI.Components/Controls/RichMessageTextControl.axaml.cs"] = (
            "a neutral veil behind inline code, readable on every bubble",
            "Color.FromArgb(48,128,128,128)"),
        ["ui/Nx.UI.Components/Controls/ScreenSnipOverlayControl.cs"] = (
            "the snip overlay draws over a picture of the screen, not over the app",
            "#101415 #23282B #262B2E #4F595E #66000000 #ECEFF0 #EF4444 Brushes.White Color.FromArgb(130,255,255,255) Color.FromArgb(136,0,0,0) Color.FromArgb(160,105,116,122) Color.FromArgb(220,21,24,26) Color.FromArgb(242,21,24,26) Colors.White"),
        ["ui/Nx.UI.Components/Media/BitmapCropper.cs"] = (
            "annotation ink burnt into the captured picture",
            "Brushes.Red"),
        ["ui/Nx.UI.Components/Views/PhotoViewerView.axaml"] = (
            "the photo viewer is on black in both themes; its neutrals are the dark tokens",
            "#0B0D0E #101415 #15181A #1C2023 #23282B #262B2E #2C3337 #40FFFFFF #661C2023 #98A2A8 #A7B1B6 #B315181A #CC15181A #E615181A #E623282B #ECEFF0 #FFFFFF"),
        ["ui/Nx.UI.Components/Windows/PhotoViewerWindow.cs"] = (
            "the window behind the photo viewer",
            "#0B0D0E"),
    };

    [Fact]
    public void ViewsAndCode_HoldNoColourOutsideTheFixedList()
    {
        Dictionary<string, SortedSet<string>> found = new(StringComparer.Ordinal);
        foreach (string layer in (string[])["ui", "app"])
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, layer), "*.*", SearchOption.AllDirectories))
            {
                string path = RepositoryLayout.Relative(file);
                if ((!path.EndsWith(".axaml", StringComparison.Ordinal) && !path.EndsWith(".cs", StringComparison.Ordinal))
                    || path.Contains("/bin/", StringComparison.Ordinal)
                    || path.Contains("/obj/", StringComparison.Ordinal)
                    || path == Theme)
                {
                    continue;
                }

                string[] colors = [.. ColorsIn(File.ReadAllText(file))];
                if (colors.Length > 0)
                {
                    found[path] = new SortedSet<string>(colors, StringComparer.Ordinal);
                }
            }
        }

        List<string> violations = [];
        foreach ((string path, SortedSet<string> colors) in found)
        {
            HashSet<string> allowed = s_fixedFiles.TryGetValue(path, out (string Reason, string Colors) entry)
                ? [.. entry.Colors.Split(' ')]
                : [];
            violations.AddRange(colors.Where(c => !allowed.Contains(c)).Select(c => $"{path}: {c}"));
        }

        Assert.True(
            violations.Count == 0,
            $"Use a key of {Theme}. A colour that must not follow the theme goes into the list of this test with its reason:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

        // An entry that no longer matches anything is removed, so the list cannot hide a later colour.
        Assert.Empty(s_fixedFiles.SelectMany(e => e.Value.Colors.Split(' ')
            .Where(c => !found.TryGetValue(e.Key, out SortedSet<string>? colors) || !colors.Contains(c))
            .Select(c => $"{e.Key}: {c}")));
    }

    [Fact]
    public void ThemeFile_KeepsOnlyListedKeysOutsideTheTwoThemes()
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, Theme));
        string shared = text[text.IndexOf("</ResourceDictionary.ThemeDictionaries>", StringComparison.Ordinal)..];
        string[] keys = [.. ColorKey().Matches(shared).Select(static m => m.Groups[1].Value)];

        Assert.NotEmpty(keys);
        Assert.All(keys, k => Assert.Contains(s_fixedKeys, f => k.StartsWith(f.Prefix, StringComparison.Ordinal)));
        Assert.All(s_fixedKeys, f => Assert.Contains(keys, k => k.StartsWith(f.Prefix, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("<Border Background=\"#338BFF\" />", "#338BFF")]
    [InlineData("<Setter Property=\"Foreground\" Value=\"White\" />", "Property=\"Foreground\"Value=\"White\"")]
    [InlineData("<TextBlock Text=\"{Binding Name}\" Foreground=\"Red\" />", "Foreground=\"Red\"")]
    [InlineData("<Border BoxShadow=\"0 8 24 0 #66000000\" />", "#66000000")]
    [InlineData("new SolidColorBrush(Color.Parse(\"#FFF\"))", "#FFF")]
    [InlineData("Color.FromArgb(48, 1, 2, 3)", "Color.FromArgb(48,1,2,3)")]
    [InlineData("Pen pen = new(Brushes.Red);", "Brushes.Red")]
    [InlineData("Color.Parse(\"Red\")", "Color.Parse(\"Red\"")]
    [InlineData("SolidColorBrush.Parse(\"White\")", "Brush.Parse(\"White\"")]
    [InlineData("<Border BoxShadow=\"0 8 24 0 Black\" />", "BoxShadow=\"08240Black")]
    [InlineData("<Setter Property=\"BoxShadow\" Value=\"inset 0 0 2 Red, 0 1 2 #fff\" />", "Property=\"BoxShadow\"Value=\"inset002Red")]
    public void Scanner_FindsAColour(string source, string expected) => Assert.Contains(expected, ColorsIn(source));

    private static IEnumerable<string> ColorsIn(string source)
        => ColorLiteral().Matches(source).Select(static m => m.Value.Replace(" ", string.Empty, StringComparison.Ordinal))
            .Where(static v => !v.EndsWith(".Transparent", StringComparison.Ordinal) && !v.EndsWith("=\"Transparent\"", StringComparison.Ordinal));

    [GeneratedRegex(
        @"#(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{3,4})\b(?=[""<\s])"
        + @"|(?:Foreground|Background|Fill|Stroke|BorderBrush|Color|SelectionBrush|CaretBrush)=""[A-Za-z]+"""
        + @"|Property=""(?:Foreground|Background|Fill|Stroke|BorderBrush)""\s+Value=""[A-Za-z]+"""
        + @"|Color\.From(?:Argb|Rgb|UInt32)\([^)]*\)"
        + @"|\b(?:Brushes|Colors)\.[A-Z][A-Za-z]+"
        + @"|(?:Color|Brush)\.(?:Try)?Parse\(""[A-Za-z]+"""
        + @"|(?:BoxShadow=|Property=""BoxShadow""\s+Value=|BoxShadows?\.Parse\()""(?:[^""{]*?[ ,])?(?!inset\b)[A-Za-z]+(?=["",])")]
    private static partial Regex ColorLiteral();

    [GeneratedRegex(@"x:Key=""(Nx\.[A-Za-z0-9]+)""\s+(?:Color|StartPoint)=")]
    private static partial Regex ColorKey();
}
