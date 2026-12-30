// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Runtime.InteropServices;
using Nx.UI.Core.Updates;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class ReleaseDecisionTests
{
    [Theory]
    [InlineData("2.0.0", "", false, AppUpdateStatus.Available, false)]
    [InlineData("1.5.0", "", false, AppUpdateStatus.UpToDate, false)]
    [InlineData("1.4.0", "", false, AppUpdateStatus.UpToDate, false)]
    [InlineData("2.0.0", "1.6.0", false, AppUpdateStatus.Available, true)]
    [InlineData("2.0.0", "1.5.0", false, AppUpdateStatus.Available, false)]
    [InlineData("2.0.0", "", true, AppUpdateStatus.Available, true)]
    [InlineData("1.5.0", "1.6.0", true, AppUpdateStatus.UpToDate, false)]
    public void Evaluate_OffersOnlyANewerRelease(
        string published,
        string minimum,
        bool anotherWireVersion,
        AppUpdateStatus status,
        bool mandatory)
    {
        ReleaseChannelManifest manifest = Manifest(published, minimum, "win-x64");

        AppUpdateSnapshot snapshot = ReleaseDecision.Evaluate(
            manifest,
            manifest.Artifacts["win-x64"],
            "1.5.0",
            anotherWireVersion,
            canAutoInstall: true);

        Assert.Equal(status, snapshot.Status);
        Assert.Equal(mandatory, snapshot.IsMandatory);
        Assert.Equal(status == AppUpdateStatus.Available ? published : null, snapshot.AvailableVersion);
        Assert.Equal("1.5.0", snapshot.CurrentVersion);
        Assert.Equal("https://releases.example.com/notes", snapshot.ReleaseNotesUrl);
        Assert.True(snapshot.CanAutoInstall);
    }

    [Fact]
    public void Evaluate_OffersNothingWithoutAnArtifactForThisProcessor()
    {
        ReleaseChannelManifest manifest = Manifest("2.0.0", "1.6.0", "win-arm64");
        ReleaseArtifactEntry? artifact = ReleaseDecision.SelectWindowsArtifact(manifest, Architecture.X64, installer: false);

        AppUpdateSnapshot snapshot = ReleaseDecision.Evaluate(manifest, artifact, "1.5.0", protocolMismatch: true, canAutoInstall: false);

        Assert.Null(artifact);
        Assert.Equal(AppUpdateStatus.UpToDate, snapshot.Status);
        Assert.Null(snapshot.AvailableVersion);
        Assert.False(snapshot.IsMandatory);
        Assert.False(snapshot.CanAutoInstall);
    }

    [Theory]
    [InlineData(Architecture.X64, false, "win-x64")]
    [InlineData(Architecture.Arm64, false, "win-arm64")]
    [InlineData(Architecture.X64, true, "win-x64-install")]
    [InlineData(Architecture.Arm64, true, "win-arm64-install")]
    public void SelectWindowsArtifact_TakesTheOneForTheProcessor(Architecture architecture, bool installer, string expected)
    {
        ReleaseChannelManifest manifest = Manifest("2.0.0", "", "win-x64", "win-arm64", "win-x64-install", "win-arm64-install");

        Assert.Same(manifest.Artifacts[expected], ReleaseDecision.SelectWindowsArtifact(manifest, architecture, installer));
    }

    [Theory]
    [InlineData(false, "win-x64")]
    [InlineData(true, "win-x64-install")]
    public void SelectWindowsArtifact_GivesArm64TheX64BuildWhenItHasNone(bool installer, string expected)
    {
        ReleaseChannelManifest manifest = Manifest("2.0.0", "", "win-x64", "win-x64-install");

        Assert.Same(manifest.Artifacts[expected], ReleaseDecision.SelectWindowsArtifact(manifest, Architecture.Arm64, installer));
    }

    [Fact]
    public void SelectWindowsArtifact_GivesAThirtyTwoBitProgramTheX86Build()
    {
        ReleaseChannelManifest manifest = Manifest("2.0.0", "", "win-x64", "win-x86", "win-arm64", "win-x64-install", "win-x86-install");

        Assert.Same(manifest.Artifacts["win-x86"], ReleaseDecision.SelectWindowsArtifact(manifest, Architecture.X86, installer: false));
    }

    [Fact]
    public void SelectWindowsArtifact_GivesAThirtyTwoBitProgramNoInstallerToDownload()
    {
        ReleaseChannelManifest manifest = Manifest("2.0.0", "", "win-x86", "win-x64-install", "win-x86-install");

        Assert.Null(ReleaseDecision.SelectWindowsArtifact(manifest, Architecture.X86, installer: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectWindowsArtifact_GivesAThirtyTwoBitProgramNothingElse(bool installer)
    {
        ReleaseChannelManifest manifest = Manifest("2.0.0", "", "win-x64", "win-arm64", "win-x64-install", "win-arm64-install");

        Assert.Null(ReleaseDecision.SelectWindowsArtifact(manifest, Architecture.X86, installer));
    }

    [Theory]
    [InlineData(Architecture.X86, Architecture.X86, Architecture.X86)]
    [InlineData(Architecture.X86, Architecture.X64, Architecture.X86)]
    [InlineData(Architecture.X86, Architecture.Arm64, Architecture.X86)]
    [InlineData(Architecture.X64, Architecture.X64, Architecture.X64)]
    [InlineData(Architecture.X64, Architecture.Arm64, Architecture.Arm64)]
    [InlineData(Architecture.Arm64, Architecture.Arm64, Architecture.Arm64)]
    public void EditionArchitecture_KeepsAThirtyTwoBitProgramOnItsEdition(Architecture process, Architecture system, Architecture expected) =>
        Assert.Equal(expected, ReleaseDecision.EditionArchitecture(process, system));

    private static ReleaseChannelManifest Manifest(string version, string minimum, params string[] keys)
    {
        ReleaseChannelManifest manifest = new()
        {
            Version = version,
            MinimumSupportedVersion = minimum,
            ReleaseNotesUrl = "https://releases.example.com/notes",
        };
        foreach (string key in keys)
        {
            manifest.Artifacts[key] = new ReleaseArtifactEntry { Url = $"https://releases.example.com/{key}" };
        }

        return manifest;
    }
}
