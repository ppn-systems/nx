// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Releases;

namespace Nx.UI.Core.Updates;

/// <summary>Whether the app offers the release of a verified manifest.</summary>
public static class ReleaseOffer
{
    /// <summary>
    /// Offers the manifest's release when it is for this device and newer than <paramref name="currentVersion"/>.
    /// The offer is mandatory below the minimum supported version or after the server refused this wire version.
    /// </summary>
    public static AppUpdateSnapshot Evaluate(
        ReleaseChannelManifest manifest,
        bool isForThisDevice,
        string currentVersion,
        bool protocolMismatch,
        bool canAutoInstall)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        bool currentParsed = ReleaseVersion.TryParse(currentVersion, out ReleaseVersion current);
        bool isNewer = isForThisDevice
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
