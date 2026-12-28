// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using Nx.Install.Domain;

namespace Nx.Install.Presentation;

/// <summary>Bilingual (Vietnamese / English) UI strings for the standalone quick installer, updater, and uninstaller.</summary>
internal static partial class InstallStrings
{
    private const ushort PrimaryLangVietnamese = 0x002A;

    private static readonly bool s_isVi = DetectIsVietnamese();

    internal static bool IsVietnamese => s_isVi;

    internal static bool IsVietnameseLanguage(ushort langId) => (langId & 0x03FF) == PrimaryLangVietnamese;

    internal static string SelectVersionSubtitle => s_isVi
        ? "Chọn phiên bản và phạm vi cài đặt trên thiết bị này"
        : "Choose the release version and installation scope for this device";

    internal static string VersionLabel => s_isVi ? "Phiên bản phát hành:" : "Release version:";

    internal static string LoadingVersions => s_isVi ? "Đang tải danh sách phiên bản..." : "Loading available versions...";

    internal static string AvailableVersionsReady(int count) => s_isVi
        ? $"Đã tìm thấy {count} phiên bản khả dụng."
        : $"Found {count} available release version(s).";

    internal static string RefreshButton => s_isVi ? "Tải lại" : "Refresh";

    internal static string ScopeLabel => s_isVi ? "Phạm vi cài đặt:" : "Installation scope:";

    internal static string ScopeCurrentUser(string path) => s_isVi
        ? $"Chỉ tài khoản hiện tại ({path})"
        : $"Current user only ({path})";

    internal static string ScopeAllUsers(string path) => s_isVi
        ? $"Tất cả người dùng ({path})"
        : $"All users ({path})";

    internal static string InstallButton => s_isVi ? "Cài đặt" : "Install";

    internal static string CancelButton => s_isVi ? "Hủy" : "Cancel";

    internal static string Preparing => s_isVi ? "Đang chuẩn bị..." : "Preparing...";

    internal static string CheckingRelease => s_isVi ? "Đang kiểm tra phiên bản mới nhất..." : "Checking latest release...";

    internal static string StoppingRunningApp => s_isVi ? "Đang đóng ứng dụng đang chạy..." : "Closing running application...";

    internal static string ExtractingFiles => s_isVi ? "Đang giải nén tệp cài đặt..." : "Extracting installation files...";

    internal static string BackingUp => s_isVi ? "Đang sao lưu phiên bản hiện tại..." : "Backing up current version...";

    internal static string StartingApp => s_isVi ? "Đang khởi động ứng dụng..." : "Starting application...";

    internal static string InstallCompleted => s_isVi ? "Cài đặt hoàn tất." : "Installation complete.";

    internal static string UpdateApplied => s_isVi ? "Cập nhật hoàn tất." : "Update applied.";

    internal static string RemovingShortcuts => s_isVi ? "Đang gỡ lối tắt và mục đăng ký..." : "Removing shortcuts and registration...";

    internal static string RemovingFiles => s_isVi ? "Đang gỡ tệp ứng dụng (giữ nguyên dữ liệu người dùng)..." : "Removing application files (preserving user data)...";

    internal static string UninstallCompleted => s_isVi ? "Đã gỡ cài đặt xong." : "Uninstall complete.";

    internal static string CancelConfirmMessage => s_isVi
        ? "Quá trình cài đặt đang diễn ra. Bạn có chắc muốn hủy?"
        : "Installation is in progress. Are you sure you want to cancel?";

    internal static string VersionNotAvailable(string version) => VersionNotAvailable(version, s_isVi);

    internal static string VersionNotAvailable(string version, bool vietnamese) => vietnamese
        ? $"Không có phiên bản {version} để cài đặt."
        : $"Version {version} is not available.";

    internal static string Downloading(string displayName, string version) =>
        s_isVi
            ? (string.IsNullOrWhiteSpace(version) ? $"Đang tải {displayName}..." : $"Đang tải {displayName} {version}...")
            : (string.IsNullOrWhiteSpace(version) ? $"Downloading {displayName}..." : $"Downloading {displayName} {version}...");

    internal static string RetryingDownload(int attempt, int maxAttempts) =>
        s_isVi
            ? $"Kết nối gián đoạn, đang thử lại ({attempt}/{maxAttempts})..."
            : $"Connection interrupted, retrying ({attempt}/{maxAttempts})...";

    internal static string DownloadDetail(double downloadedMb, double totalMb, double speedMbPerSec)
    {
        if (totalMb > 0d)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{downloadedMb:0.0} / {totalMb:0.0} MB • {speedMbPerSec:0.0} MB/s");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{downloadedMb:0.0} MB • {speedMbPerSec:0.0} MB/s");
    }

    internal static string UninstallConfirmMessage(string displayName) =>
        s_isVi
            ? $"Gỡ cài đặt {displayName}?\n\nDữ liệu trò chuyện đã mã hóa của bạn trên máy vẫn được giữ nguyên."
            : $"Uninstall {displayName}?\n\nYour encrypted chat data on this device will be preserved.";

    internal static string FormatError(Exception exception, string displayName)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is BrandPackageNotFoundException)
        {
            return s_isVi
                ? $"Chưa có gói cài đặt Windows nào được phát hành cho {displayName} trên GitHub Releases."
                : $"No Windows installation package has been published for {displayName} on GitHub Releases yet.";
        }

        if (exception is ReleaseVersionNotFoundException versionNotFound)
        {
            return VersionNotAvailable(versionNotFound.Version);
        }

        if (exception is HttpRequestException httpEx)
        {
            if (httpEx.StatusCode == HttpStatusCode.NotFound)
            {
                return s_isVi
                    ? "Không tìm thấy tệp phát hành trên máy chủ (HTTP 404)."
                    : "Release file was not found on the server (HTTP 404).";
            }

            if (httpEx.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return s_isVi
                    ? "Máy chủ GitHub tạm giới hạn yêu cầu tải xuống. Vui lòng thử lại sau ít phút."
                    : "GitHub temporarily rate-limited the download request. Please try again in a few minutes.";
            }

            return s_isVi
                ? "Không thể kết nối tới máy chủ tải xuống. Vui lòng kiểm tra kết nối mạng."
                : "Could not connect to the download server. Please check your network connection.";
        }

        return exception.Message;
    }

    private static bool DetectIsVietnamese()
    {
        if (OperatingSystem.IsWindows())
        {
            return IsVietnameseLanguage(GetUserDefaultUILanguage());
        }

        return CultureInfo.CurrentUICulture.Name.StartsWith("vi", StringComparison.OrdinalIgnoreCase);
    }

    [LibraryImport("kernel32.dll")]
    private static partial ushort GetUserDefaultUILanguage();
}
