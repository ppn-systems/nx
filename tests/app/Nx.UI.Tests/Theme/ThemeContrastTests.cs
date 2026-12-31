// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Nx.UI.Tests.Theme;

/// <summary>
/// WCAG contrast of the palette in both themes: text at least 4.5:1 on every surface it is drawn on; control borders,
/// icons that carry meaning and focus at least 3:1. A new use of a colour on a new surface adds its pair here.
/// </summary>
public sealed class ThemeContrastTests
{
    private const string Surfaces = "Surface SidebarBg SurfaceRaised Elevated SurfaceHover SurfaceSelected SurfacePill AccentSoft RailBg";

    private static readonly (string Foreground, string Backgrounds)[] s_text =
    [
        ("TextPrimary", Surfaces + " BubbleOther QuoteBgOther MentionRowBg HighlightRowBg PinnedBannerBg ReactionBg ReactionMineBg PollFill PollFillQuiet"),
        ("TextSecondary", Surfaces + " BubbleOther BubbleMine QuoteBgOther MentionRowBg HighlightRowBg PinnedBannerBg PollFill PollFillQuiet"),
        ("TextMuted", Surfaces + " BubbleOther QuoteBgOther MentionRowBg PinnedBannerBg InternalNoteBackground"),
        ("RailForeground", "RailBg RailItemBg"),
        ("RailMuted", "RailBg"),
        ("RailItemActiveFg", "RailItemActiveBg"),
        ("Accent", "Surface SidebarBg SurfaceRaised SurfacePill AccentSoft SurfaceSelected"),
        ("SidebarBg", "TextMuted"),
        ("TextOnAccent", "PrimaryButtonBg AccentHover InternalNoteFill"),
        ("Link", Surfaces + " BubbleOther BubbleMine QuoteBgOther QuoteBgMine PinnedBannerBg MentionRowBg"),
        ("BubbleMineText", "BubbleMine QuoteBgMine"),
        ("TextPrimary", "BubbleMine"),
        ("BubbleMineMuted", "BubbleMine QuoteBgMine AttachmentPreviewCanvasBg:light"),
        ("MentionTextOther", "BubbleOther"),
        ("MentionTextMine", "BubbleMine"),
        ("InternalNoteText", "InternalNoteBackground"),
        ("InternalNoteAccent", "InternalNoteBackground"),
        ("OverseeText", "OverseeBannerBg"),
        ("TextOnDanger", "UnreadBadge"),
        ("Danger", "Surface SidebarBg SurfaceRaised SurfacePill SurfaceHover DangerBg"),
        ("Success", "Surface SidebarBg SurfaceRaised SuccessBg"),
        ("Warning", "Surface SidebarBg SurfaceRaised SurfaceHover"),
        ("TextOnColor", "ZaloBadge MessengerBadge FileBadge0 FileBadge1 FileBadge2 FileBadge3 FileBadge4 FileBadge5 FileBadge6 FileBadge7"),
    ];

    private static readonly (string Foreground, string Backgrounds)[] s_marks =
    [
        ("ControlBorder", "Surface SidebarBg SurfaceRaised"),
        ("Accent", "Surface SidebarBg SurfaceRaised"),
        ("TextOnColor", "ToolTile0 ToolTile1 ToolTile2 ToolTile3 ToolTile4 ToolTile5 ToolTile6 ToolTile7 ToolTile8"),
        // The current entry is told by its blue icon; the light square behind it only adds to that.
        ("RailItemActiveFg", "RailBg"),
        ("InternalNoteBorder", "Surface InternalNoteBackground"),
        ("OverseeBannerBorder", "Surface OverseeBannerBg"),
        ("ReactionMineBorder", "Surface ReactionMineBg"),
        ("UnreadBadge", "SidebarBg SurfaceSelected RailBg"),
        ("Online", "SidebarBg"),
        // The marks of a poll option, on the share drawn behind it.
        ("TextMuted", "SidebarBg PollFill PollFillQuiet"),
        ("Accent", "PollFill PollFillQuiet"),
        ("Link", "BubbleMine"),
        ("Danger", "BubbleMine"),
        ("Accent", "BubbleMine"),
        ("Warning", "BubbleOther"),
        ("DisabledText", "DisabledFill"),
        ("GroupAdminKey", "GroupAdminChip"),
        // The unread badge has a ring of the bar's colour around it.
        ("RailBg", "UnreadBadge"),
    ];

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Text_IsReadableOnEverySurfaceItIsDrawnOn(string theme) => AssertContrast(theme, s_text, 4.5);

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void BordersIconsAndFocus_StandOutFromTheirSurface(string theme) => AssertContrast(theme, s_marks, 3.0);

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void LabelColours_StandOutFromTheSurfacesTheyAreDrawnOn(string theme)
        => AssertContrast(
            theme,
            [.. Enumerable.Range(0, 8).Select(static i => (string.Create(CultureInfo.InvariantCulture, $"LabelColor{i}"), Surfaces))],
            3.0);

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void TextOnAvatarsAndMediaScrim_IsReadable(string theme)
    {
        ThemePalette palette = ThemePalette.Instance;
        Rgba white = palette.Color(theme, "Nx.TextOnColor");
        List<string> failures = [];
        foreach ((string key, Rgba[] stops) in palette.Gradients)
        {
            foreach (Rgba stop in stops)
            {
                Check(failures, $"TextOnColor on {key}", white, stop, 4.5);
            }
        }

        // The worst case below a translucent scrim is a white picture.
        Check(failures, "TextOnColor on MediaScrim", white, palette.Color(theme, "Nx.MediaScrim").Over(new Rgba(255, 255, 255, 255)), 4.5);
        // The play triangle is a mark, not text, on the lighter veil of a video.
        Check(failures, "TextOnColor on VideoPlayVeil", white, palette.Color(theme, "Nx.VideoPlayVeil").Over(new Rgba(255, 255, 255, 255)), 3.0);
        Assert.Equal(6, palette.Gradients.Count);
        Assert.Empty(failures);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void OwnAndOtherBubbles_AreToldApart(string theme)
    {
        ThemePalette palette = ThemePalette.Instance;

        // Told apart by hue more than by lightness, so the distance of the colours counts, not their contrast ratio.
        Assert.True(Rgba.Distance(palette.Color(theme, "Nx.BubbleMine"), palette.Color(theme, "Nx.BubbleOther")) >= 16);
        Assert.True(Rgba.Distance(palette.Color(theme, "Nx.BubbleMine"), palette.Color(theme, "Nx.Surface")) >= 12);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void PartsOfTheStorageBar_AreToldApart(string theme)
    {
        ThemePalette palette = ThemePalette.Instance;
        Assert.True(Rgba.Distance(palette.Color(theme, "Nx.PrimaryButtonBg"), palette.Color(theme, "Nx.StorageOtherBar")) >= 20);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void LoadingPlaceholders_AreSeenOnTheListAndOnTheChat(string theme)
    {
        ThemePalette palette = ThemePalette.Instance;

        // Decoration, not a mark that carries meaning: it only has to be visible where it is drawn.
        Assert.True(Rgba.Distance(palette.Color(theme, "Nx.Skeleton"), palette.Color(theme, "Nx.SidebarBg")) >= 6);
        Assert.True(Rgba.Distance(palette.Color(theme, "Nx.Skeleton"), palette.Color(theme, "Nx.Surface")) >= 6);
    }

    private static void AssertContrast(string theme, (string Foreground, string Backgrounds)[] pairs, double minimum)
    {
        ThemePalette palette = ThemePalette.Instance;
        List<string> failures = [];
        foreach ((string foreground, string backgrounds) in pairs)
        {
            foreach (string entry in backgrounds.Split(' '))
            {
                // "Key:light" is a surface that stays light in both themes, where the light text colour is drawn.
                string[] parts = entry.Split(':');
                string foregroundTheme = parts.Length > 1 ? "Light" : theme;
                Check(
                    failures,
                    $"{foreground} on {parts[0]}",
                    palette.Color(foregroundTheme, "Nx." + foreground),
                    palette.Color(theme, "Nx." + parts[0]),
                    minimum);
            }
        }

        Assert.Empty(failures);
    }

    private static void Check(List<string> failures, string name, Rgba foreground, Rgba background, double minimum)
    {
        double ratio = Rgba.Contrast(foreground, background);
        if (ratio < minimum)
        {
            failures.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: {ratio:0.00}:1, needs {minimum}:1"));
        }
    }
}
