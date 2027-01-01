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
        ("Nx.ToolTile", "the tiles of the tool menus keep their colour in both themes, under a white icon"),
        ("Nx.MediaScrim", "a dark veil over pictures and video, whatever the theme"),
        ("Nx.Preview", "the theme choices in the settings show each look whichever theme is on"),
        ("Nx.StorageOtherBar", "the second part of the storage bar, a lighter blue than the app's own part"),
        ("Nx.GroupAdmin", "an amber key on a dark chip over an avatar, whatever the theme"),
        ("Nx.VideoPlayVeil", "a light veil over a video, so that the picture shows through"),
    ];

    /// <summary>Files that hold colours of their own, with exactly those colours.</summary>
    private static readonly Dictionary<string, (string Reason, string Colors)> s_fixedFiles = new(StringComparer.Ordinal)
    {
        ["ui/Nx.UI.Components/Controls/AvatarBadgeControl.axaml.cs"] = (
            "avatar colours, the fallback for Nx.Avatar0..5",
            "#05875F #0C857B #2563EB #2B6CB0 #4338CA #6D28D9 #B36205 #BE123C #CD4D0B #DB2777 #E11D48"),
        ["ui/Nx.UI.Components/Controls/FileTypeBadgeControl.axaml"] = (
            "the folded corner drawn on a file type colour",
            "#44FFFFFF"),
        ["ui/Nx.UI.Components/Controls/FileTypeBadgeControl.axaml.cs"] = (
            "file type colours, the fallback for Nx.FileBadge0..7",
            "#0B7EB2 #12883E #2A78CD #3B827B #4B5563 #7C3AED #B36205 #CA4C4D"),
        ["ui/Nx.UI.Components/Controls/Messages/RichMessageTextControl.axaml.cs"] = (
            "a neutral veil behind inline code, readable on every bubble",
            "Color.FromArgb(48,128,128,128)"),
        ["ui/Nx.UI.Components/Controls/ScreenSnip/ScreenSnipOverlayControl.cs"] = (
            "the snip overlay draws over a picture of the screen, not over the app",
            "#1D4ED8 #2563EB #262B34 #374151 #3B4252 #3B82F6 #66000000 #E5E7EB #EF4444 Brushes.White Color.FromArgb(130,255,255,255) Color.FromArgb(136,0,0,0) Color.FromArgb(160,75,85,99) Color.FromArgb(220,22,25,30) Color.FromArgb(242,24,27,33) Colors.White"),
        ["ui/Nx.UI.Components/Converters/ArgbBrushConverter.cs"] = (
            "the colour an organization chose for a step of a deal; it is data, the same in both themes",
            "Color.FromUInt32(argb)"),
        ["ui/Nx.UI.Components/Controls/ScreenSnip/BitmapCropper.cs"] = (
            "annotation ink burnt into the captured picture",
            "Brushes.Red"),
        ["ui/Nx.UI.Components/Views/SharedMedia/PhotoViewerView.axaml"] = (
            "the photo viewer is on black in both themes",
            "#0E1013 #13161B #16191E #1A1E25 #1B2028 #1D4ED8 #1E232B #232830 #252A32 #2D333E #323946 #3B82F6 #40FFFFFF #661A1E25 #6B7280 #9CA3AF #B31F242D #CC1F242D #D1D5DB #E5E7EB #E61F242D #E62C3340 #F3F4F6 #FFFFFF"),
        ["ui/Nx.UI.Components/Views/Profile/ProfileDialogView.axaml"] = (
            "the cover of a profile that has no picture of its own, the same in both themes",
            "#0D6EFD #1E3A5F"),
        ["ui/Nx.UI.Components/Windows/PhotoViewerWindow.cs"] = (
            "the window behind the photo viewer",
            "#0E1013"),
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
