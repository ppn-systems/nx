// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.InteropServices;

namespace Nx.UI.Core.Updates;

/// <summary>What a verified manifest means for this build: which artifact is its own, and whether to offer it.</summary>
public static class ReleaseDecision
{
    /// <summary>Chooses the Windows archive, or the installer, for <paramref name="architecture"/>; ARM64 falls back to x64.</summary>
    public static ReleaseArtifactEntry? SelectWindowsArtifact(ReleaseChannelManifest manifest, Architecture architecture, bool installer)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        string suffix = installer ? "-install" : string.Empty;
        if (architecture == Architecture.Arm64
            && manifest.Artifacts.TryGetValue("win-arm64" + suffix, out ReleaseArtifactEntry? arm64))
        {
            return arm64;
        }

        return manifest.Artifacts.TryGetValue("win-x64" + suffix, out ReleaseArtifactEntry? x64) ? x64 : null;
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
