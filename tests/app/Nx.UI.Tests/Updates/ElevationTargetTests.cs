// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Nx.Install.Application;
using Nx.Install.Domain;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class ElevationTargetTests
{
    private static readonly InstallLocations s_locations = new(
        BrandInstallProfile.FromCurrentBrand(),
        Path.Combine(Path.GetTempPath(), "program-files"),
        Path.Combine(Path.GetTempPath(), "local-app-data"));

    private static readonly string s_downloaded = Path.Combine(Path.GetTempPath(), "downloads", "Nx-Install.exe");

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void Choose_ElevatesAnInstalledCopyForAThirtyTwoBitInstallerElsewhere(bool fromTemp, bool installed, bool setup)
    {
        string? chosen = Choose(is32Bit: true, fromTemp, s_downloaded, installed, setup);

        Assert.Equal(installed ? s_locations.InstallerPath : setup ? s_locations.SetupInstallerPath : null, chosen);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public void Choose_FallsBackToTheMsiCopyOrNothingForAThirtyTwoBitInstaller(bool fromTemp, bool installed, bool setup)
    {
        string? chosen = Choose(is32Bit: true, fromTemp, s_downloaded, installed, setup);

        Assert.Equal(installed ? s_locations.InstallerPath : setup ? s_locations.SetupInstallerPath : null, chosen);
        Assert.NotEqual(s_downloaded, chosen);
    }

    [Fact]
    public void Choose_ElevatesAThirtyTwoBitInstallerThatLiesInAProtectedFolder()
    {
        Assert.Equal(s_locations.InstallerPath, Choose(true, false, s_locations.InstallerPath, true, true));
        Assert.Equal(s_locations.SetupInstallerPath, Choose(true, false, s_locations.SetupInstallerPath, true, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Choose_KeepsTheSixtyFourBitInstallerElevatingItself(bool installed) =>
        Assert.Equal(s_downloaded, Choose(is32Bit: false, fromTemp: false, s_downloaded, installed, installed));

    [Fact]
    public void Choose_KeepsTheSixtyFourBitTemporaryCopyElevatingAnInstalledOne()
    {
        Assert.Equal(s_locations.InstallerPath, Choose(false, true, s_downloaded, true, true));
        Assert.Equal(s_locations.SetupInstallerPath, Choose(false, true, s_downloaded, false, false));
    }

    [Fact]
    public void Choose_KnowsBothSetupFoldersOfASixtyFourBitInstaller()
    {
        InstallLocations two = new(
            BrandInstallProfile.FromCurrentBrand(), "program-files", "local-app-data", "program-files-x86");

        // The MSI is a 32-bit package: its installer is in the other Program Files.
        Assert.Equal(two.OtherSetupInstallerPath, ElevationTarget.Choose(false, true, s_downloaded, two, path => path == two.OtherSetupInstallerPath));
        Assert.Equal(two.SetupInstallerPath, ElevationTarget.Choose(false, true, s_downloaded, two, path => path == two.SetupInstallerPath));
        Assert.Equal(two.InstallerPath, ElevationTarget.Choose(false, true, s_downloaded, two, static _ => true));
    }

    // The window of the MSI's folder or of a download, before and after it installed the app.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Choose_ElevatesTheInstallerBesideTheAppAfterASuccess(bool is32Bit)
    {
        string own = is32Bit ? s_locations.SetupInstallerPath : s_downloaded;
        static bool Exists(string path) => path == s_locations.InstallerPath;

        Assert.Equal(own, ElevationTarget.Choose(is32Bit, fromTemp: false, own, s_locations, static path => path != s_locations.InstallerPath));
        Assert.Equal(s_locations.InstallerPath, ElevationTarget.Choose(is32Bit, fromTemp: false, own, s_locations, Exists, afterSuccess: true));
        Assert.Equal(own, ElevationTarget.Choose(is32Bit, fromTemp: false, own, s_locations, static _ => false, afterSuccess: true));
    }

    private static string? Choose(bool is32Bit, bool fromTemp, string self, bool installed, bool setup) =>
        ElevationTarget.Choose(is32Bit, fromTemp, self, s_locations, path =>
            string.Equals(path, s_locations.InstallerPath, StringComparison.Ordinal) ? installed
            : string.Equals(path, s_locations.SetupInstallerPath, StringComparison.Ordinal) && setup);
}
