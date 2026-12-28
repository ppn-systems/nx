// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Nx.Setup;

/// <summary>Bilingual (Vietnamese / English) UI strings for the standalone installer.</summary>
internal static partial class SetupStrings
{
    private const ushort PrimaryLangVietnamese = 0x002A;

    private static readonly bool s_isVietnamese = DetectVietnamese();

    internal static bool IsVietnameseLanguage(ushort langId) => (langId & 0x03FF) == PrimaryLangVietnamese;

    internal static string Preparing => s_isVietnamese ? "Đang chuẩn bị..." : "Preparing...";

    internal static string CheckingRelease => s_isVietnamese ? "Đang kiểm tra phiên bản mới nhất..." : "Checking latest release...";

    internal static string StoppingRunningApp => s_isVietnamese ? "Đang đóng ứng dụng đang chạy..." : "Closing running application...";

    internal static string ExtractingFiles => s_isVietnamese ? "Đang giải nén tệp cài đặt..." : "Extracting installation files...";

    internal static string BackingUp => s_isVietnamese ? "Đang sao lưu phiên bản hiện tại..." : "Backing up current version...";

    internal static string StartingApp => s_isVietnamese ? "Đang khởi động ứng dụng..." : "Starting application...";

    internal static string InstallCompleted => s_isVietnamese ? "Cài đặt hoàn tất." : "Installation complete.";

    internal static string UpdateApplied => s_isVietnamese ? "Cập nhật hoàn tất." : "Update applied.";

    internal static string RemovingShortcuts => s_isVietnamese ? "Đang gỡ lối tắt và mục đăng ký..." : "Removing shortcuts and registration...";

    internal static string RemovingFiles => s_isVietnamese ? "Đang gỡ tệp ứng dụng (giữ nguyên dữ liệu người dùng)..." : "Removing application files (preserving user data)...";

    internal static string UninstallCompleted => s_isVietnamese ? "Đã gỡ cài đặt xong." : "Uninstall complete.";

    internal static string CancelConfirmMessage => s_isVietnamese
        ? "Quá trình cài đặt đang diễn ra. Bạn có chắc muốn hủy?"
        : "Installation is in progress. Are you sure you want to cancel?";

    internal static string Downloading(string displayName, string version) =>
        s_isVietnamese
            ? $"Đang tải {displayName} {version}..."
            : $"Downloading {displayName} {version}...";

    internal static string RetryingDownload(int attempt, int maxAttempts) =>
        s_isVietnamese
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
        s_isVietnamese
            ? $"Gỡ cài đặt {displayName}?\n\nDữ liệu trò chuyện đã mã hóa của bạn trên máy vẫn được giữ nguyên."
            : $"Uninstall {displayName}?\n\nYour encrypted chat data on this device will be preserved.";

    private static bool DetectVietnamese()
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
