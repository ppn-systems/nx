// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Nx.UI.Core.Updates;

/// <summary>What a verified manifest means for this build: which artifact is its own, and whether to offer it.</summary>
public static class ReleaseDecision
{
    /// <summary>
    /// The architecture a release is chosen for. A 32-bit program runs the 32-bit edition, on whatever Windows; every
    /// other one follows Windows, so that an x64 program on ARM64 moves to an ARM64 build when there is one.
    /// </summary>
    public static Architecture EditionArchitecture(Architecture process, Architecture operatingSystem) =>
        process == Architecture.X86 ? Architecture.X86 : operatingSystem;

    /// <summary>
    /// The Windows targets a program of <paramref name="architecture"/> takes, the preferred one first: x86 takes its
    /// own and no other, ARM64 falls back to x64.
    /// </summary>
    public static IReadOnlyList<string> WindowsTargets(Architecture architecture) =>
        architecture == Architecture.X86 ? ["win-x86"]
        : architecture == Architecture.Arm64 ? ["win-arm64", "win-x64"]
        : ["win-x64"];

    /// <summary>The Windows archive, or the installer, for <paramref name="architecture"/> (<see cref="WindowsTargets"/>).</summary>
    /// <remarks>
    /// A 32-bit program is never given an installer, whatever the manifest offers: that installer would run a
    /// kernel32.dll lying beside it, so it only ever comes from the MSI, into a folder administrators alone write.
    /// </remarks>
    public static ReleaseArtifactEntry? SelectWindowsArtifact(ReleaseChannelManifest manifest, Architecture architecture, bool installer)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (installer && architecture == Architecture.X86)
        {
            return null;
        }

        string suffix = installer ? "-install" : string.Empty;
        foreach (string target in WindowsTargets(architecture))
        {
            if (manifest.Artifacts.TryGetValue(target + suffix, out ReleaseArtifactEntry? artifact))
            {
                return artifact;
            }
        }

        return null;
    }

    /// <summary>
    /// Offers the manifest's release when it has an artifact for this device and is newer than <paramref name="currentVersion"/>.
    /// The offer is mandatory below the minimum supported version or after the server refused this wire version.
    /// </summary>
    public static AppUpdateSnapshot Evaluate(
        ReleaseChannelManifest manifest,
        ReleaseArtifactEntry? artifact,
        string currentVersion,
        bool protocolMismatch,
        bool canAutoInstall)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        bool currentParsed = ReleaseVersion.TryParse(currentVersion, out ReleaseVersion current);
        bool isNewer = artifact is not null
            && currentParsed
            && ReleaseVersion.TryParse(manifest.Version, out ReleaseVersion remote)
            && remote > current;
        bool belowMinimum = currentParsed
            && ReleaseVersion.TryParse(manifest.MinimumSupportedVersion, out ReleaseVersion minimum)
            && current < minimum;

        return new AppUpdateSnapshot(
            isNewer ? AppUpdateStatus.Available : AppUpdateStatus.UpToDate,
            currentVersion,
            isNewer ? manifest.Version : null,
            manifest.ReleaseNotesUrl,
            0d,
            IsMandatory: isNewer && (protocolMismatch || belowMinimum),
            canAutoInstall,
            ErrorMessage: null);
    }
}
