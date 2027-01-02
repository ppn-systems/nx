// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Runtime.InteropServices;
using Nx.Releases;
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

        AppUpdateSnapshot snapshot = ReleaseOffer.Evaluate(
            manifest,
            isForThisDevice: true,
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
        ReleaseArtifactEntry? artifact = ReleaseDecision.SelectWindowsArtifact(manifest, Architecture.X64);

        AppUpdateSnapshot snapshot = ReleaseOffer.Evaluate(manifest, artifact is not null, "1.5.0", protocolMismatch: true, canAutoInstall: false);

        Assert.Null(artifact);
        Assert.Equal(AppUpdateStatus.UpToDate, snapshot.Status);
        Assert.Null(snapshot.AvailableVersion);
        Assert.False(snapshot.IsMandatory);
        Assert.False(snapshot.CanAutoInstall);
    }

    [Theory]
    [InlineData(Architecture.X64, "win-x64")]
    [InlineData(Architecture.Arm64, "win-arm64")]
    public void SelectWindowsArtifact_TakesTheArchiveForTheProcessor_NeverAnInstaller(Architecture architecture, string expected)
    {
        ReleaseChannelManifest manifest = Manifest("2.0.0", "", "win-x64-install", "win-arm64-install", "win-x64", "win-arm64");

        Assert.Same(manifest.Artifacts[expected], ReleaseDecision.SelectWindowsArtifact(manifest, architecture));
    }

    [Fact]
    public void SelectWindowsArtifact_GivesArm64TheX64BuildWhenItHasNone()
    {
        ReleaseChannelManifest manifest = Manifest("2.0.0", "", "win-x64");

        Assert.Same(manifest.Artifacts["win-x64"], ReleaseDecision.SelectWindowsArtifact(manifest, Architecture.Arm64));
    }

    [Fact]
    public void SelectWindowsArtifact_GivesAThirtyTwoBitProgramTheX86Build()
    {
        ReleaseChannelManifest manifest = Manifest("2.0.0", "", "win-x64", "win-x86", "win-arm64");

        Assert.Same(manifest.Artifacts["win-x86"], ReleaseDecision.SelectWindowsArtifact(manifest, Architecture.X86));
    }

    [Fact]
    public void SelectWindowsArtifact_GivesAThirtyTwoBitProgramNothingElse()
    {
        ReleaseChannelManifest manifest = Manifest("2.0.0", "", "win-x64", "win-arm64");

        Assert.Null(ReleaseDecision.SelectWindowsArtifact(manifest, Architecture.X86));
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
