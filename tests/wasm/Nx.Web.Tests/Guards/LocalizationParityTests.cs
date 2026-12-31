// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Xunit;

namespace Nx.Web.Tests.Guards;

/// <summary>
/// Vietnamese (default) and English resources must define the same keys, and every key used from Razor or the toast
/// service must exist in both.
/// </summary>
public sealed partial class LocalizationParityTests
{
    [Fact]
    public void Resx_VietnameseAndEnglish_HaveIdenticalKeySets()
    {
        Dictionary<string, string> vi = Load("Resources/Strings.resx");
        Dictionary<string, string> en = Load("Resources/Strings.en.resx");

        Assert.Empty(vi.Keys.Except(en.Keys));
        Assert.Empty(en.Keys.Except(vi.Keys));
        Assert.DoesNotContain(vi, p => string.IsNullOrWhiteSpace(p.Value));
        Assert.DoesNotContain(en, p => string.IsNullOrWhiteSpace(p.Value));
    }

    [Fact]
    public void Razor_LocalizerKeys_ExistInBothResx()
    {
        Dictionary<string, string> vi = Load("Resources/Strings.resx");
        Dictionary<string, string> en = Load("Resources/Strings.en.resx");
        foreach (string file in PortalAssets.RazorFiles())
        {
            foreach (Match m in LocalizerKey().Matches(File.ReadAllText(file)))
            {
                string key = m.Groups[1].Value;
                Assert.True(vi.ContainsKey(key) && en.ContainsKey(key), $"{Path.GetFileName(file)}: key '{key}' is missing from a resx file");
            }

            foreach (Match m in ResourceLiteral().Matches(File.ReadAllText(file)))
            {
                string key = m.Groups[1].Value;
                Assert.True(vi.ContainsKey(key) && en.ContainsKey(key), $"{Path.GetFileName(file)}: key '{key}' is missing from a resx file");
            }
        }

    }

    [Fact]
    public void ChannelPresentationTable_EveryTextKey_ExistsInBothResx()
    {
        Dictionary<string, string> vi = Load("Resources/Strings.resx");
        Dictionary<string, string> en = Load("Resources/Strings.en.resx");
        ChannelPresentation[] rows = [.. ChannelPresentationTable.All, ChannelPresentationTable.Unknown];

        string[] keys = [.. rows.SelectMany(TextKeys.Of)];

        Assert.Contains(rows, static r => r.QrLogin is not null);
        Assert.Contains(rows, static r => r.AccessToken is not null);
        Assert.All(keys, key => Assert.True(vi.ContainsKey(key) && en.ContainsKey(key), $"key '{key}' is missing from a resx file"));
    }

    [Fact]
    public void CatalogScreens_EveryComposedOrReturnedTextKey_ExistsInBothResx()
    {
        Dictionary<string, string> vi = Load("Resources/Strings.resx");
        Dictionary<string, string> en = Load("Resources/Strings.en.resx");
        string[] keys =
        [
            .. TagColor.Palette.Select(static c => "Tags_Color_" + c.Key),
            .. PortalAssets.WasmSourceFiles().SelectMany(static f => CatalogKey().Matches(File.ReadAllText(f)).Select(static m => m.Groups[1].Value)).Distinct(),
        ];

        Assert.Contains("QuickReplies_Error_Limit", keys);
        Assert.All(keys, key => Assert.True(vi.ContainsKey(key) && en.ContainsKey(key), $"key '{key}' is missing from a resx file"));
    }

    [GeneratedRegex(@"""((?:Tags|QuickReplies|Nav|Proxy|StaffFile|Files)_[A-Za-z0-9_]*[A-Za-z0-9])""")]
    private static partial Regex CatalogKey();

    // One place for the tone mark in "oa": a reader who sees "Xóa" on a button and "Xoá" in the question reads two words.
    [Fact]
    public void Vietnamese_SpellsXoaAndKhoaOneWay()
        => Assert.DoesNotContain(Load("Resources/Strings.resx"), static pair => OtherToneSpelling().IsMatch(pair.Value));

    [GeneratedRegex(@"(kho|xo)á\b", RegexOptions.IgnoreCase)]
    private static partial Regex OtherToneSpelling();

    private static Dictionary<string, string> Load(string relative)
        => XDocument.Parse(PortalAssets.ReadSource(relative)).Root!.Elements("data")
            .ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")!.Value, StringComparer.Ordinal);

    [GeneratedRegex(@"L\[""([A-Za-z0-9_]+)""\]")]
    private static partial Regex LocalizerKey();

    [GeneratedRegex(@"""((?:Toast|State|Channels_Manager)_[A-Za-z0-9_]+)""")]
    private static partial Regex ResourceLiteral();
}
