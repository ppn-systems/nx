// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Validates the whitelabel brand catalog under <c>brands/</c>, client project imports, and generated native/web assets.
/// </summary>
public sealed class BrandCatalogStructureTests
{
    private static readonly string[] s_clientBrandProjects =
    [
        "Nx.Releases",
        "Nx.UI.Components",
        "Nx.Shell",
        "Nx.Desktop",
        "Nx.Install",
        "Nx.Android",
        "Nx.iOS",
    ];

    [Fact]
    public void ClientProjects_ImportBrandPropsAndTargets_AndServerSatellitesDoNot()
    {
        foreach (ProductionProject project in RepositoryLayout.Projects)
        {
            string xml = File.ReadAllText(project.ProjectPath).Replace('\\', '/');
            bool importsProps = xml.Contains("brands/Brand.props", StringComparison.Ordinal);
            bool importsTargets = xml.Contains("brands/Brand.targets", StringComparison.Ordinal);

            if (s_clientBrandProjects.Contains(project.ProjectName, StringComparer.Ordinal))
            {
                Assert.True(importsProps, $"{project.ProjectName} must import brands/Brand.props.");
                Assert.True(importsTargets, $"{project.ProjectName} must import brands/Brand.targets.");
            }
            else
            {
                Assert.False(importsProps, $"{project.ProjectName} must not import brands/Brand.props.");
                Assert.False(importsTargets, $"{project.ProjectName} must not import brands/Brand.targets.");
            }
        }
    }

    [Fact]
    public void DefaultIosAppIconSet_HasOpaqueMarketingIcon()
    {
        string icon1024 = Path.Combine(RepositoryLayout.Root, "brands", "nx", "ios", "AppIcon.appiconset", "icon-1024.png");
        AssertPng(icon1024, 1024, 1024, requireOpaqueRgb: true);
    }

    [Fact]
    public void EveryBrandFolder_MatchesItsPropsAndHasValidNativeAndWebAssets()
    {
        string brandsRoot = Path.Combine(RepositoryLayout.Root, "brands");
        string[] brandDirs = [.. Directory.GetDirectories(brandsRoot)
            .Where(static d => !string.Equals(Path.GetFileName(d), "nx", StringComparison.Ordinal))
            .OrderBy(static d => d, StringComparer.Ordinal)];

        Assert.NotEmpty(brandDirs);

        foreach (string dir in brandDirs)
        {
            string slug = Path.GetFileName(dir);
            string jsonPath = Path.Combine(dir, "brand.json");
            string propsPath = Path.Combine(dir, "brand.props");
            Assert.True(File.Exists(jsonPath), $"Missing {slug}/brand.json");
            Assert.True(File.Exists(propsPath), $"Missing {slug}/brand.props (run python scripts/generate-brand-assets.py)");

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            JsonElement root = doc.RootElement;
            XDocument props = XDocument.Load(propsPath);

            AssertProp(props, "BrandSlug", root.GetProperty("slug").GetString()!);
            AssertProp(props, "BrandDisplayName", root.GetProperty("displayName").GetString()!);
            AssertProp(props, "BrandShortName", root.GetProperty("shortName").GetString()!);
            AssertProp(props, "BrandWorkspaceTitle", root.GetProperty("workspaceTitle").GetString()!);
            AssertProp(props, "BrandAssemblyName", root.GetProperty("assemblyName").GetString()!);
            AssertProp(props, "BrandApplicationId", root.GetProperty("applicationId").GetString()!);
            AssertProp(props, "BrandStorageCompany", root.GetProperty("storageCompany").GetString()!);
            AssertProp(props, "BrandStorageProduct", root.GetProperty("storageProduct").GetString()!);
            AssertProp(props, "BrandThemeColor", root.GetProperty("themeColor").GetString()!);
            AssertProp(props, "BrandTileColor", root.GetProperty("tileColor").GetString()!);
            AssertProp(props, "BrandDefaultServerHost", root.GetProperty("defaultServerHost").GetString()!);
            AssertProp(props, "BrandDefaultOrganizationSlug", root.GetProperty("defaultOrganizationSlug").GetString()!);

            // Desktop
            AssertPng(Path.Combine(dir, "desktop", "logo.png"), 1024, 1024, requireOpaqueRgb: true);
            AssertIco(Path.Combine(dir, "desktop", "logo.ico"), minimumFrames: 5);

            // Android
            AssertPng(Path.Combine(dir, "android", "mipmap-xxxhdpi", "ic_launcher.png"), 192, 192, requireOpaqueRgb: false);
            AssertPng(Path.Combine(dir, "android", "mipmap-xxxhdpi", "ic_launcher_foreground.png"), 432, 432, requireOpaqueRgb: false);
            Assert.True(File.Exists(Path.Combine(dir, "android", "values", "colors.xml")));
            Assert.True(File.Exists(Path.Combine(dir, "android", "values", "strings.xml")));

            string statXmlPath = Path.Combine(dir, "android", "drawable", "ic_stat_nx.xml");
            Assert.True(File.Exists(statXmlPath), $"Missing {statXmlPath}");
            XDocument statDoc = XDocument.Load(statXmlPath);
            Assert.Equal("vector", statDoc.Root!.Name.LocalName);
            List<XElement> paths = [.. statDoc.Descendants().Where(static e => e.Name.LocalName == "path")];
            Assert.NotEmpty(paths);
            XNamespace androidNs = "http://schemas.android.com/apk/res/android";
            Assert.All(paths, p => Assert.Equal("#FFFFFFFF", p.Attribute(androidNs + "fillColor")?.Value));

            // iOS
            AssertPng(Path.Combine(dir, "ios", "AppIcon.appiconset", "icon-1024.png"), 1024, 1024, requireOpaqueRgb: true);
            Assert.True(File.Exists(Path.Combine(dir, "ios", "AppIcon.appiconset", "Contents.json")));

            // Web domains
            foreach (JsonElement domainEl in root.GetProperty("webDomains").EnumerateArray())
            {
                string domain = domainEl.GetString()!;
                string webDir = Path.Combine(RepositoryLayout.Root, "wasm", "Nx.Web", "wwwroot", "brands", domain);
                Assert.True(Directory.Exists(webDir), $"Missing wwwroot/brands/{domain}");
                Assert.True(File.Exists(Path.Combine(webDir, "brand.json")));
                Assert.True(File.Exists(Path.Combine(webDir, "manifest.webmanifest")));
            }
        }
    }

    private static void AssertProp(XDocument props, string name, string expected)
    {
        string? actual = props.Descendants(name).FirstOrDefault()?.Value;
        Assert.Equal(expected, actual);
    }

    private static void AssertPng(string path, int expectedWidth, int expectedHeight, bool requireOpaqueRgb)
    {
        Assert.True(File.Exists(path), $"Missing PNG: {path}");
        byte[] bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 25 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47, $"{path} is not a PNG");
        int width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        int height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        Assert.Equal((expectedWidth, expectedHeight), (width, height));
        if (requireOpaqueRgb)
        {
            byte colorType = bytes[25];
            Assert.Equal(2, colorType);
        }
    }

    private static void AssertIco(string path, int minimumFrames)
    {
        Assert.True(File.Exists(path), $"Missing ICO: {path}");
        byte[] bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 6 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0, $"{path} is not an ICO");
        int count = bytes[4] | (bytes[5] << 8);
        Assert.True(count >= minimumFrames, $"{path} has {count} icon frames, expected at least {minimumFrames}");
    }
}
