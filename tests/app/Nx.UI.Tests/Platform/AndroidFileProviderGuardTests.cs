// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Nx.UI.Tests.Platform;

/// <summary>
/// The Android app exports no content provider, and a <c>FileProvider</c> gives out only the folder of the copies made for
/// other apps. Read from the files, because no test here can run the Android head.
/// </summary>
public sealed class AndroidFileProviderGuardTests
{
    private static readonly XNamespace s_android = "http://schemas.android.com/apk/res/android";

    [Fact]
    public void Manifest_ExportsNoProvider()
    {
        XDocument manifest = XDocument.Load(Path.Combine(HeadDirectory(), "AndroidManifest.xml"));

        Assert.NotEmpty(manifest.Descendants("provider"));
        Assert.Empty(ExportedProviders(manifest));
    }

    [Fact]
    public void ProviderPaths_NameOnlyTheDedicatedFolder()
    {
        string[] files = Directory.GetFiles(Path.Combine(HeadDirectory(), "Resources", "xml"), "*paths*.xml");
        XDocument paths = XDocument.Load(Assert.Single(files));

        Assert.Equal(["cache-path:handoff/"], Entries(paths));
    }

    [Fact]
    public void TheScan_FindsAnExportedProviderAndAWiderPath()
    {
        XDocument exported = XDocument.Parse(
            """<manifest xmlns:android="http://schemas.android.com/apk/res/android"><application><provider android:name="a" android:exported="true" /><provider android:name="b" /></application></manifest>""");
        XDocument wide = XDocument.Parse("""<paths><cache-path name="h" path="handoff/" /><files-path name="all" path="." /></paths>""");

        Assert.Equal(["a", "b"], ExportedProviders(exported));
        Assert.Equal(["cache-path:handoff/", "files-path:."], Entries(wide));
    }

    // A provider without the attribute counts: the default has changed between API levels.
    private static IEnumerable<string> ExportedProviders(XDocument manifest)
        => manifest.Descendants("provider")
            .Where(provider => (string?)provider.Attribute(s_android + "exported") != "false")
            .Select(provider => (string?)provider.Attribute(s_android + "name") ?? string.Empty);

    private static IEnumerable<string> Entries(XDocument paths)
        => paths.Root!.Elements().Select(entry => entry.Name.LocalName + ":" + (string?)entry.Attribute("path"));

    private static string HeadDirectory()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Nx.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(
            dir?.FullName ?? throw new InvalidOperationException("Repository root (Nx.sln) not found above the test output directory."),
            "app",
            "Nx.Android");
    }
}
