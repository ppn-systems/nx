// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>
/// The production service worker must keep taking its asset list from the generated manifest and never cache
/// configuration or version files.
/// </summary>
public sealed partial class ServiceWorkerTests
{
    [Fact]
    public void Published_NeverCache_StillListsConfigAndVersionFiles()
    {
        string js = PortalAssets.ReadWwwroot("service-worker.published.js");
        Match never = NeverCachePattern().Match(js);

        Assert.True(never.Success, "NEVER_CACHE not found");
        foreach (string part in new[] { "appsettings", @"version\.json", @"service-worker\.js", @"service-worker-assets\.js" })
        {
            Assert.Contains(part, never.Groups[1].Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Published_Revision_IsAtLeastTwo()
    {
        Match revision = RevisionPattern().Match(PortalAssets.ReadWwwroot("service-worker.published.js"));

        Assert.True(revision.Success, "REVISION not found");
        Assert.True(int.Parse(revision.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= 2);
    }

    [Fact]
    public void Published_DoesNotHardCodeAssetList()
    {
        string js = PortalAssets.ReadWwwroot("service-worker.published.js");

        Assert.DoesNotContain("manifest.webmanifest", js, StringComparison.Ordinal);
        Assert.DoesNotContain("img/", js, StringComparison.Ordinal);
        Assert.Contains("self.assetsManifest.assets", js, StringComparison.Ordinal);
    }

    [Fact]
    public void UpdateJs_StillReadsNxBuildMeta()
        => Assert.Contains("nx-build", PortalAssets.ReadWwwroot("js/update.js"), StringComparison.Ordinal);

    [GeneratedRegex(@"const NEVER_CACHE = (/.*/);")]
    private static partial Regex NeverCachePattern();

    [GeneratedRegex(@"const REVISION = (\d+);")]
    private static partial Regex RevisionPattern();
}
