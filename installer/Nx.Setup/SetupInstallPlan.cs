// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using Nx.UI.Core.Updates;

namespace Nx.Setup;

/// <summary>Language selected by the user in the interactive setup wizard.</summary>
public enum SetupLanguage
{
    /// <summary>Vietnamese (Tiếng Việt).</summary>
    Vietnamese = 0,

    /// <summary>English.</summary>
    English = 1,
}

/// <summary>Installable release version discovered from the stable manifest or GitHub Releases.</summary>
public sealed record AvailableReleaseOption(
    string Version,
    string Channel,
    bool IsPrerelease,
    string ReleaseNotesUrl,
    ReleaseArtifactEntry Artifact)
{
    /// <summary>Formats a human-readable label for the version selector dropdown.</summary>
    public string FormatLabel(SetupLanguage language, bool isRecommended)
    {
        bool vi = language == SetupLanguage.Vietnamese;
        string channelText = this.IsPrerelease
            ? (vi ? "Bản thử nghiệm" : "Pre-release")
            : (vi ? "Ổn định" : "Stable");
        string recommendedText = isRecommended
            ? (vi ? " — Khuyên dùng" : " — Recommended")
            : string.Empty;
        double sizeMb = this.Artifact.SizeBytes > 0
            ? this.Artifact.SizeBytes / (1024d * 1024d)
            : 0d;

        return sizeMb > 0d
            ? string.Create(CultureInfo.InvariantCulture, $"v{this.Version} ({channelText}{recommendedText}) • {sizeMb:0.0} MB")
            : $"v{this.Version} ({channelText}{recommendedText})";
    }
}

/// <summary>Complete installation configuration chosen by the user before downloading begins.</summary>
public sealed record SetupInstallPlan(
    string InstallDir,
    AvailableReleaseOption SelectedRelease,
    bool CreateDesktopShortcut,
    bool CreateStartMenuShortcut,
    bool RegisterWindowsStartup,
    bool MachineScope = false)
{
    /// <summary>Validates and normalizes a user-entered installation folder path.</summary>
    public static bool TryValidateInstallDirectory(
        string? rawPath,
        string userDataDir,
        SetupLanguage language,
        out string normalizedPath,
        out string error)
    {
        bool vi = language == SetupLanguage.Vietnamese;
        normalizedPath = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            error = vi
                ? "Vui lòng chọn thư mục cài đặt hợp lệ."
                : "Please choose a valid installation folder.";
            return false;
        }

        string full;
        try
        {
            full = Path.GetFullPath(rawPath.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = vi
                ? "Đường dẫn thư mục cài đặt không hợp lệ."
                : "The installation folder path is not valid.";
            return false;
        }

        string? root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root)
            && string.Equals(
                Path.TrimEndingDirectorySeparator(full),
                Path.TrimEndingDirectorySeparator(root),
                StringComparison.OrdinalIgnoreCase))
        {
            error = vi
                ? "Không thể cài đặt trực tiếp vào thư mục gốc ổ đĩa. Vui lòng chọn một thư mục con."
                : "Cannot install directly into a drive root. Please choose a subfolder.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(userDataDir))
        {
            string fullUserData = Path.TrimEndingDirectorySeparator(Path.GetFullPath(userDataDir));
            string trimmedInstall = Path.TrimEndingDirectorySeparator(full);
            if (string.Equals(trimmedInstall, fullUserData, StringComparison.OrdinalIgnoreCase)
                || trimmedInstall.StartsWith(fullUserData + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                error = vi
                    ? "Thư mục cài đặt không được trùng với thư mục dữ liệu người dùng đã mã hóa."
                    : "The installation folder cannot overlap the encrypted user data directory.";
                return false;
            }
        }

        normalizedPath = Path.TrimEndingDirectorySeparator(full);
        return true;
    }
}
