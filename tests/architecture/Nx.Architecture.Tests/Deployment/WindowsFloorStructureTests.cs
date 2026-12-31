// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Nx.Install.Application;
using Xunit;

namespace Nx.Architecture.Tests.Deployment;

/// <summary>
/// The oldest Windows stands in two places, the installer and the MSI that carries it: an MSI with a lower floor would
/// report success and leave an installer that refuses, a higher one would keep out a Windows the app supports.
/// </summary>
public sealed partial class WindowsFloorStructureTests
{
    [GeneratedRegex(@"CURRENTBUILDNUMBER\s*>=\s*(\d+)")]
    private static partial Regex Floor();

    [Fact]
    public void TheMsiRefusesBelowTheSameBuildAsTheInstaller()
    {
        XDocument package = XDocument.Load(Path.Combine(RepositoryLayout.Root, "installer", "msi", "Package.wxs"));
        string condition = Assert.Single(
            package.Descendants().Where(static e => e.Name.LocalName == "Launch"),
            static e => e.Attribute("Condition")!.Value.Contains("CURRENTBUILDNUMBER", System.StringComparison.Ordinal))
            .Attribute("Condition")!.Value;

        Match floor = Floor().Match(condition);

        Assert.True(floor.Success, condition);
        Assert.Equal(WindowsFloor.MinimumBuild, int.Parse(floor.Groups[1].Value, CultureInfo.InvariantCulture));
    }
}
