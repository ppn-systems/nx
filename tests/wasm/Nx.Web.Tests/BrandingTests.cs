// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>
/// Brand assets, web manifest and logo placement. Razor placement is a source check because this project has no
/// Razor host (no bUnit, no reference to the portal assembly).
/// </summary>
public sealed partial class BrandingTests
{
    [Fact]
    public void IndexHtml_LinksFaviconAppleIconManifestAndThemeColor()
    {
        string html = PortalAssets.ReadWwwroot("index.html");

        Assert.Matches(@"<link rel=""icon"" href=""img/favicon\.ico""", html);
        Assert.Matches(@"<link rel=""icon"" type=""image/png"" sizes=""32x32"" href=""img/favicon-32\.png""", html);
        Assert.Matches(@"<link rel=""apple-touch-icon"" href=""img/apple-touch-icon\.png""", html);
        Assert.Matches(@"<link rel=""manifest"" href=""manifest\.webmanifest""", html);
        Assert.Matches(@"<meta name=""theme-color""", html);
    }

    [Fact]
    public void IndexHtml_BootLogo_IsAnImageFromImgFolder()
    {
        string html = PortalAssets.ReadWwwroot("index.html");

        Assert.Matches(@"class=""boot-logo""[^>]*>\s*<img src=""img/logo\.png"" alt="""" width=""\d+"" height=""\d+""", html);
    }

    [Fact]
    public void IndexHtml_KeepsBootIdsAndBuildMeta()
    {
        string html = PortalAssets.ReadWwwroot("index.html");

        foreach (string id in new[] { "boot", "boot-bar", "boot-fill", "boot-text", "boot-retry" })
        {
            Assert.Contains($"id=\"{id}\"", html, StringComparison.Ordinal);
        }

        Assert.Contains("name=\"nx-build\" content=\"dev\"", html, StringComparison.Ordinal);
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
    public void Shell_SignIn_ConfigError_And_Splash_RenderTheBrandMark()
    {
        foreach (string file in new[] { "Layout/MainLayout.razor", "Layout/LoginForm.razor", "Layout/ConfigError.razor", "Layout/ChangePasswordForm.razor", "Layout/Splash.razor" })
        {
            string text = PortalAssets.ReadSource(file);
            Assert.True(text.Contains("<BrandMark", StringComparison.Ordinal) || text.Contains("img/logo.png", StringComparison.Ordinal), file + " does not render the brand mark");
        }
    }

    [GeneratedRegex(@"(?:href|src)=""(img/[^""]+)""")]
    private static partial Regex ImgReference();

    private static void AssertImage(string src, string? sizes)
    {
        string path = PortalAssets.WwwrootPath(src);
        Assert.True(File.Exists(path), "missing file: " + src);
        byte[] bytes = File.ReadAllBytes(path);
        if (src.EndsWith(".ico", StringComparison.Ordinal))
        {
            Assert.True(bytes.Length > 6 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0, src + " is not an ICO file");
            return;
        }

        Assert.True(bytes.Length > 24 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47, src + " is not a PNG file");
        int width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        int height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        if (sizes is not null)
        {
            Assert.Equal(sizes, $"{width}x{height}");
        }

        Assert.True(bytes.Length < 40 * 1024, src + " is larger than 40 KB");
    }
}
