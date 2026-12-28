// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Updates;

/// <summary>Current lifecycle state of the client auto-update subsystem.</summary>
public enum AppUpdateStatus
{
    /// <summary>No update check has run yet or state was reset.</summary>
    Idle = 0,

    /// <summary>Checking the release channel manifest.</summary>
    Checking = 1,

    /// <summary>The installed client matches or exceeds the latest published release.</summary>
    UpToDate = 2,

    /// <summary>A newer release is available to download or open.</summary>
    Available = 3,

    /// <summary>Downloading and verifying the update package.</summary>
    Downloading = 4,

    /// <summary>Update package is verified and staged for installation.</summary>
    ReadyToInstall = 5,

    /// <summary>Update check or download failed.</summary>
    Failed = 6,
}

/// <summary>Immutable UI-facing snapshot of the current update status.</summary>
public sealed record AppUpdateSnapshot(
    AppUpdateStatus Status,
    string CurrentVersion,
    string? AvailableVersion,
    string? ReleaseNotesUrl,
    double DownloadProgress,
    bool IsMandatory,
    bool CanAutoInstall,
    string? ErrorMessage)
{
    /// <summary>Creates the initial idle snapshot for a given current version.</summary>
    public static AppUpdateSnapshot Initial(string currentVersion) =>
        new(
            AppUpdateStatus.Idle,
            currentVersion,
            AvailableVersion: null,
            ReleaseNotesUrl: null,
            DownloadProgress: 0d,
            IsMandatory: false,
            CanAutoInstall: false,
            ErrorMessage: null);
}
