// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests.Guards;

/// <summary>
/// Brand assets, the web manifest and the boot contract of <c>index.html</c> that the scripts and the publish step rely on.
/// </summary>
public sealed partial class BrandingTests
{
    [Fact]
    public void IndexHtml_KeepsBootIdsAndBuildMeta()
    {
        string html = PortalAssets.ReadWwwroot("index.html");

        foreach (string id in new[] { "boot", "boot-bar", "boot-fill", "boot-text", "boot-retry", "boot-logo-img" })
        {
            Assert.Contains($"id=\"{id}\"", html, StringComparison.Ordinal);
        }

        Assert.Contains("name=\"nx-build\" content=\"dev\"", html, StringComparison.Ordinal);
        Assert.Contains("<script src=\"js/brand.js\"></script>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<link rel=\"manifest\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Manifest_HasRequiredMembers()
    {
        using JsonDocument doc = JsonDocument.Parse(PortalAssets.ReadWwwroot("manifest.webmanifest"));
        JsonElement root = doc.RootElement;

        foreach (string member in new[] { "name", "short_name", "start_url", "theme_color", "background_color" })
        {
            Assert.True(root.TryGetProperty(member, out JsonElement value) && value.GetString()!.Length > 0, "manifest member missing: " + member);
        }

        Assert.Equal("standalone", root.GetProperty("display").GetString());
        JsonElement[] icons = [.. root.GetProperty("icons").EnumerateArray()];
        Assert.Contains(icons, i => i.GetProperty("sizes").GetString() == "192x192" && i.GetProperty("type").GetString() == "image/png");
        Assert.Contains(icons, i => i.GetProperty("sizes").GetString() == "512x512" && i.GetProperty("type").GetString() == "image/png");
        Assert.Contains(icons, i => i.GetProperty("purpose").GetString() == "maskable");
    }

    [Fact]
    public void Manifest_And_IndexHtml_ReferencedFiles_Exist_AndAreValidImages()
    {
        string html = PortalAssets.ReadWwwroot("index.html");
        string[] fromHtml = [.. ImgReference().Matches(html).Select(m => m.Groups[1].Value)];
        using JsonDocument doc = JsonDocument.Parse(PortalAssets.ReadWwwroot("manifest.webmanifest"));
        (string Src, string Sizes)[] fromManifest = [.. doc.RootElement.GetProperty("icons").EnumerateArray()
            .Select(i => (i.GetProperty("src").GetString()!, i.GetProperty("sizes").GetString()!))];

        Assert.NotEmpty(fromHtml);
        foreach (string src in fromHtml)
        {
            AssertImage(src, null);
        }

        foreach ((string src, string sizes) in fromManifest)
        {
            AssertImage(src, sizes);
        }

        AssertImage("img/apple-touch-icon.png", "180x180");
        AssertImage("img/favicon-16.png", "16x16");
        AssertImage("img/favicon-32.png", "32x32");
    }

    [Fact]
    public void BrandFolders_HaveMatchingManifestsBrandJsEntriesAndValidIcons()
    {
        string brandsRoot = PortalAssets.WwwrootPath("brands");
        Assert.True(Directory.Exists(brandsRoot), "Missing wwwroot/brands directory");
        string[] domainDirs = Directory.GetDirectories(brandsRoot);
        Assert.NotEmpty(domainDirs);

        string brandJs = PortalAssets.ReadWwwroot("js/brand.js");
        foreach (string dir in domainDirs)
        {
            string domain = Path.GetFileName(dir);
            Assert.Contains($"\"{domain}\":", brandJs, StringComparison.Ordinal);

            string brandJsonPath = Path.Combine(dir, "brand.json");
            string manifestPath = Path.Combine(dir, "manifest.webmanifest");
            Assert.True(File.Exists(brandJsonPath), $"{domain}: missing brand.json");
            Assert.True(File.Exists(manifestPath), $"{domain}: missing manifest.webmanifest");

            using JsonDocument brand = JsonDocument.Parse(File.ReadAllText(brandJsonPath));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));

            Assert.Equal(brand.RootElement.GetProperty("adminTitleVi").GetString(), manifest.RootElement.GetProperty("name").GetString());
            Assert.Equal(brand.RootElement.GetProperty("shortName").GetString(), manifest.RootElement.GetProperty("short_name").GetString());
            Assert.Equal(brand.RootElement.GetProperty("themeColor").GetString(), manifest.RootElement.GetProperty("theme_color").GetString());
            Assert.Equal(brand.RootElement.GetProperty("tileColor").GetString(), manifest.RootElement.GetProperty("background_color").GetString());

            foreach (JsonElement icon in manifest.RootElement.GetProperty("icons").EnumerateArray())
            {
                string src = icon.GetProperty("src").GetString()!;
                Assert.StartsWith($"/brands/{domain}/", src, StringComparison.Ordinal);
                string relative = src.TrimStart('/');
                string type = icon.GetProperty("type").GetString()!;
                if (type == "image/svg+xml")
                {
                    Assert.True(File.Exists(PortalAssets.WwwrootPath(relative)), $"missing SVG: {relative}");
                }
                else
                {
                    AssertImage(relative, type == "image/png" ? icon.GetProperty("sizes").GetString() : null);
                }
            }

            AssertImage($"brands/{domain}/logo.png", "256x256");
            AssertImage($"brands/{domain}/favicon-16.png", "16x16");
            AssertImage($"brands/{domain}/favicon-32.png", "32x32");
            AssertImage($"brands/{domain}/apple-touch-icon.png", "180x180", requireOpaqueRgb: true);
        }
    }

    [GeneratedRegex(@"(?:href|src)=""(img/[^""]+)""")]
    private static partial Regex ImgReference();

    private static void AssertImage(string src, string? sizes, bool requireOpaqueRgb = false)
    {
        string path = PortalAssets.WwwrootPath(src);
        Assert.True(File.Exists(path), "missing file: " + src);
        byte[] bytes = File.ReadAllBytes(path);
        if (src.EndsWith(".ico", StringComparison.Ordinal))
        {
            Assert.True(bytes.Length > 6 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0, src + " is not an ICO file");
            return;
        }

        Assert.True(bytes.Length > 25 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47, src + " is not a PNG file");
        int width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        int height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        if (sizes is not null)
        {
            Assert.Equal(sizes, $"{width}x{height}");
        }

        if (requireOpaqueRgb)
        {
            Assert.Equal(2, bytes[25]);
        }

        Assert.True(bytes.Length < 40 * 1024, src + " is larger than 40 KB");
    }
}
