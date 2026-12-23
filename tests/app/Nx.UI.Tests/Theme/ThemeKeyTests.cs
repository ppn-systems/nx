// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Nx.Shell.Services.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Theme;

/// <summary>Every Nx key exists in both themes and is used; the copies of fixed colours in code match the theme.</summary>
public sealed partial class ThemeKeyTests
{
    [Fact]
    public void BothThemes_DefineTheSameKeys()
    {
        ThemePalette palette = ThemePalette.Instance;

        Assert.NotEmpty(palette.ThemeKeys["Light"]);
        Assert.Equal(
            palette.ThemeKeys["Light"].Order(StringComparer.Ordinal),
            palette.ThemeKeys["Dark"].Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EveryNxKey_IsUsedSomewhere()
    {
        ThemePalette palette = ThemePalette.Instance;
        HashSet<string> used = new(StringComparer.Ordinal);
        foreach (string layer in (string[])["ui", "app"])
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(palette.Root, layer), "*.*", SearchOption.AllDirectories))
            {
                string path = file.Replace('\\', '/');
                if ((!path.EndsWith(".axaml", StringComparison.Ordinal) && !path.EndsWith(".cs", StringComparison.Ordinal))
                    || path.Contains("/bin/", StringComparison.Ordinal)
                    || path.Contains("/obj/", StringComparison.Ordinal)
                    || path.EndsWith("/ThemeResources.axaml", StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                used.UnionWith(UsedInMarkup().Matches(text).Select(static m => m.Groups[1].Value));
                used.UnionWith(UsedInCode().Matches(text).Select(static m => m.Groups[1].Value));
            }
        }

        // A key built from an index ("Nx.Avatar{index}") uses the whole numbered family.
        string[] unused = [.. palette.SharedKeys.Concat(palette.ThemeKeys["Light"])
            .Where(static key => key.StartsWith("Nx.", StringComparison.Ordinal))
            .Where(key => !used.Contains(key) && !(char.IsDigit(key[^1]) && used.Contains(key.TrimEnd("0123456789".ToCharArray()))))
            .Order(StringComparer.Ordinal)];

        Assert.Empty(unused);
    }

    [Fact]
    public void LabelColours_MatchTheTagColoursSentToTheServer()
    {
        ThemePalette palette = ThemePalette.Instance;

        for (byte index = 0; index < 8; index++)
        {
            Rgba colour = palette.Shared[$"Nx.LabelColor{index}"];
            uint argb = ((uint)colour.A << 24) | ((uint)colour.R << 16) | ((uint)colour.G << 8) | colour.B;
            Assert.Equal(argb, OmnichannelColorMapper.ToArgb(index));
        }
    }

    [Fact]
    public void ThemePreviews_ShowTheColoursOfTheThemeTheyStandFor()
    {
        ThemePalette palette = ThemePalette.Instance;
        foreach (string theme in (string[])["Light", "Dark"])
        {
            Assert.Equal(palette.Color(theme, "Nx.Surface"), palette.Shared[$"Nx.Preview{theme}Page"]);
            Assert.Equal(palette.Color(theme, "Nx.BubbleMine"), palette.Shared[$"Nx.Preview{theme}Mine"]);
            Assert.Equal(palette.Color(theme, "Nx.Accent"), palette.Shared[$"Nx.Preview{theme}Ink"]);
        }
    }

    // {DynamicResource Nx.Key} and {StaticResource Nx.Key}
    [GeneratedRegex(@"Resource (Nx\.[A-Za-z0-9.]+)\}")]
    private static partial Regex UsedInMarkup();

    // "Nx.Key" and $"Nx.Family{index}"
    [GeneratedRegex(@"""(Nx\.[A-Za-z]+[0-9]*)[""{]")]
    private static partial Regex UsedInCode();
}
