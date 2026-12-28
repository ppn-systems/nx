// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;

namespace Nx.Setup;

/// <summary>Indicates no compatible Windows installation package exists on GitHub Releases for the requested brand.</summary>
internal sealed class BrandPackageNotFoundException(string message) : InvalidOperationException(message);

/// <summary>Bilingual (Vietnamese / English) UI strings for the standalone installer and setup wizard.</summary>
internal static partial class SetupStrings
{
    private const ushort PrimaryLangVietnamese = 0x002A;

    private static SetupLanguage s_currentLanguage = DetectDefaultLanguage();

    internal static SetupLanguage CurrentLanguage
    {
        get => s_currentLanguage;
        set => s_currentLanguage = value;
    }

    private static bool IsVi => s_currentLanguage == SetupLanguage.Vietnamese;

    internal static bool IsVietnameseLanguage(ushort langId) => (langId & 0x03FF) == PrimaryLangVietnamese;

    internal static string Preparing => IsVi ? "Đang chuẩn bị..." : "Preparing...";

    internal static string CheckingRelease => IsVi ? "Đang kiểm tra phiên bản mới nhất..." : "Checking latest release...";

    internal static string StoppingRunningApp => IsVi ? "Đang đóng ứng dụng đang chạy..." : "Closing running application...";

    internal static string ExtractingFiles => IsVi ? "Đang giải nén tệp cài đặt..." : "Extracting installation files...";

    internal static string BackingUp => IsVi ? "Đang sao lưu phiên bản hiện tại..." : "Backing up current version...";

    internal static string StartingApp => IsVi ? "Đang khởi động ứng dụng..." : "Starting application...";

    internal static string InstallCompleted => IsVi ? "Cài đặt hoàn tất." : "Installation complete.";

    internal static string UpdateApplied => IsVi ? "Cập nhật hoàn tất." : "Update applied.";

    internal static string RemovingShortcuts => IsVi ? "Đang gỡ lối tắt và mục đăng ký..." : "Removing shortcuts and registration...";

    internal static string RemovingFiles => IsVi ? "Đang gỡ tệp ứng dụng (giữ nguyên dữ liệu người dùng)..." : "Removing application files (preserving user data)...";

    internal static string UninstallCompleted => IsVi ? "Đã gỡ cài đặt xong." : "Uninstall complete.";

    internal static string CancelConfirmMessage => IsVi
        ? "Quá trình cài đặt đang diễn ra. Bạn có chắc muốn hủy?"
        : "Installation is in progress. Are you sure you want to cancel?";

    internal static string Step1Title => IsVi ? "Chọn ngôn ngữ cài đặt" : "Choose Setup Language";

    internal static string Step1Subtitle => IsVi
        ? "Chọn ngôn ngữ hiển thị cho trình hướng dẫn cài đặt."
        : "Select the language to use during installation.";

    internal static string LanguagePrompt => IsVi
        ? "Ngôn ngữ trình cài đặt:"
        : "Installer language:";

    internal static string LanguageVietnameseOption => "Tiếng Việt (Mặc định)";

    internal static string LanguageEnglishOption => "English";

    internal static string Step2Title => IsVi ? "Điều khoản & Quyền riêng tư" : "Terms & Privacy Notice";

    internal static string Step2Subtitle => IsVi
        ? "Vui lòng đọc kỹ điều khoản sử dụng và thông báo bảo vệ dữ liệu cá nhân trước khi tiếp tục."
        : "Please review the terms of use and personal data protection notice before continuing.";

    internal static string AcceptTermsCheckbox => IsVi
        ? "Tôi đã đọc, hiểu và đồng ý với Điều khoản sử dụng & Chính sách quyền riêng tư"
        : "I have read, understood, and agree to the Terms of Use & Privacy Notice";

    internal static string Step3Title => IsVi ? "Phiên bản & Thư mục cài đặt" : "Version & Install Location";

    internal static string Step3Subtitle => IsVi
        ? "Chọn phiên bản cần cài đặt, vị trí lưu trữ và các tùy chọn lối tắt."
        : "Choose the version to install, destination folder, and shortcut options.";

    internal static string VersionLabel => IsVi ? "Phiên bản phát hành:" : "Release version:";

    internal static string LoadingVersions => IsVi ? "Đang tải danh sách phiên bản từ GitHub Releases..." : "Loading available versions from GitHub Releases...";

    internal static string RefreshButton => IsVi ? "Tải lại" : "Refresh";

    internal static string InstallDirLabel => IsVi ? "Thư mục cài đặt:" : "Installation folder:";

    internal static string BrowseButton => IsVi ? "Chọn..." : "Browse...";

    internal static string DesktopShortcutCheckbox => IsVi ? "Tạo lối tắt trên màn hình Desktop" : "Create a Desktop shortcut";

    internal static string StartMenuShortcutCheckbox => IsVi ? "Tạo lối tắt trong Start Menu" : "Create a Start Menu shortcut";

    internal static string WindowsStartupCheckbox => IsVi ? "Tự động mở khi khởi động Windows" : "Launch automatically when Windows starts";

    internal static string Step4Title => IsVi ? "Đang tải và cài đặt" : "Downloading & Installing";

    internal static string Step4Subtitle => IsVi
        ? "Vui lòng chờ trong khi trình cài đặt tải xuống và xác thực tệp cài đặt."
        : "Please wait while Setup downloads and verifies the application files.";

    internal static string Step5Title => IsVi ? "Cài đặt thành công" : "Installation Complete";

    internal static string Step5Subtitle => IsVi
        ? "Ứng dụng đã sẵn sàng sử dụng trên máy tính của bạn."
        : "The application is ready to use on your computer.";

    internal static string LaunchNowCheckbox(string displayName) => IsVi
        ? $"Mở {displayName} ngay sau khi đóng trình cài đặt"
        : $"Launch {displayName} now";

    internal static string Step5Summary(string displayName, string version, string installDir) => IsVi
        ? $"Đã cài đặt {displayName} phiên bản v{version} tại:\r\n{installDir}"
        : $"Installed {displayName} v{version} to:\r\n{installDir}";

    internal static string DiskSpaceSummary(double requiredMb, double freeMb)
    {
        if (freeMb > 0d)
        {
            return IsVi
                ? string.Create(CultureInfo.InvariantCulture, $"Dung lượng tải: ~{requiredMb:0.0} MB • Ổ đĩa còn trống: {freeMb:0.0} MB")
                : string.Create(CultureInfo.InvariantCulture, $"Download size: ~{requiredMb:0.0} MB • Available disk space: {freeMb:0.0} MB");
        }

        return IsVi
            ? string.Create(CultureInfo.InvariantCulture, $"Dung lượng tải: ~{requiredMb:0.0} MB")
            : string.Create(CultureInfo.InvariantCulture, $"Download size: ~{requiredMb:0.0} MB");
    }

    internal static string BackButton => IsVi ? "< Quay lại" : "< Back";

    internal static string NextButton => IsVi ? "Tiếp tục >" : "Next >";

    internal static string InstallButton => IsVi ? "Cài đặt" : "Install";

    internal static string FinishButton => IsVi ? "Hoàn tất" : "Finish";

    internal static string CancelButton => IsVi ? "Hủy" : "Cancel";

    internal static string Downloading(string displayName, string version) =>
        IsVi
            ? (string.IsNullOrWhiteSpace(version) ? $"Đang tải {displayName}..." : $"Đang tải {displayName} {version}...")
            : (string.IsNullOrWhiteSpace(version) ? $"Downloading {displayName}..." : $"Downloading {displayName} {version}...");

    internal static string RetryingDownload(int attempt, int maxAttempts) =>
        IsVi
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
        IsVi
            ? $"Gỡ cài đặt {displayName}?\n\nDữ liệu trò chuyện đã mã hóa của bạn trên máy vẫn được giữ nguyên."
            : $"Uninstall {displayName}?\n\nYour encrypted chat data on this device will be preserved.";

    internal static string GetTermsAndPrivacyText(string displayName, string companyName, SetupLanguage language)
    {
        if (language == SetupLanguage.Vietnamese)
        {
            return string.Join(
                "\r\n",
                $"THỎA THUẬN SỬ DỤNG & THÔNG BÁO QUYỀN RIÊNG TƯ — {displayName}",
                $"Đơn vị phát hành: {companyName}",
                string.Empty,
                "1. ĐIỀU KHOẢN SỬ DỤNG PHẦN MỀM",
                $"- Phần mềm {displayName} được cung cấp cho thành viên được ủy quyền của tổ chức để trao đổi nội bộ và chăm sóc khách hàng.",
                "- Tài khoản đăng nhập do quản trị viên tổ chức cấp; không sử dụng phần mềm vào mục đích phát tán tin nhắn hàng loạt trái phép, thu thập dữ liệu trái phép hoặc can thiệp kỹ thuật trái phép.",
                "- Phần mềm áp dụng giấy phép Business Source License 1.1 cho mã nguồn phân phối chính thức.",
                string.Empty,
                "2. BẢO VỆ DỮ LIỆU CÁ NHÂN & QUYỀN RIÊNG TƯ (Luật BVDLCN 91/2025 & Nghị định 356/2025)",
                "- Tổ chức của bạn xử lý thông tin tài khoản, tin nhắn, tệp đính kèm và nhật ký đăng nhập/bảo mật để vận hành hệ thống trao đổi nội bộ.",
                "- Kết nối giữa ứng dụng và máy chủ được mã hóa đầu cuối trên đường truyền (X25519 + ChaCha20-Poly1305 / TLS). Dữ liệu lưu trên thiết bị được bảo vệ bằng khóa thiết bị và chỉ mở khi đã đăng nhập.",
                "- Thông báo đẩy (Push notification) không bao giờ chứa nội dung tin nhắn hay số điện thoại.",
                "- Khi cập nhật hoặc gỡ cài đặt ứng dụng, thư mục dữ liệu đã mã hóa trên máy luôn được giữ nguyên an toàn trừ khi bạn chủ động xóa.",
                "- Bạn có quyền truy cập, chỉnh sửa, yêu cầu xóa dữ liệu hoặc rút lại sự đồng ý thông qua quản trị viên tổ chức.");
        }

        return string.Join(
            "\r\n",
            $"TERMS OF USE & PRIVACY NOTICE — {displayName}",
            $"Publisher: {companyName}",
            string.Empty,
            "1. SOFTWARE TERMS OF USE",
            $"- {displayName} is provided for authorized organization members for internal team communication and customer support.",
            "- Accounts are provisioned by your organization administrator. Unauthorized bulk messaging, automated scraping, or tampering with client binaries is prohibited.",
            "- Official distributions are governed by the Business Source License 1.1.",
            string.Empty,
            "2. PERSONAL DATA PROTECTION & PRIVACY NOTICE",
            "- Your organization processes account profile data, messages, attachments, and security/sign-in audit events solely to operate internal communication and customer care.",
            "- All client-to-server traffic is encrypted in transit (X25519 + ChaCha20-Poly1305 / TLS). Local device storage is encrypted at rest and unlocked only for a signed-in member.",
            "- Push notification payloads never contain message text or personal phone numbers.",
            "- Updating or uninstalling the application preserves your encrypted local data directory unless you explicitly remove it.",
            "- You have the right to access, correct, request erasure, or withdraw consent through your organization administrator.");
    }

    internal static string FormatError(Exception exception, string displayName)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is BrandPackageNotFoundException)
        {
            return IsVi
                ? $"Chưa có gói cài đặt Windows nào được phát hành cho {displayName} trên GitHub Releases."
                : $"No Windows installation package has been published for {displayName} on GitHub Releases yet.";
        }

        if (exception is HttpRequestException httpEx)
        {
            if (httpEx.StatusCode == HttpStatusCode.NotFound)
            {
                return IsVi
                    ? "Không tìm thấy tệp phát hành trên máy chủ (HTTP 404)."
                    : "Release file was not found on the server (HTTP 404).";
            }

            if (httpEx.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return IsVi
                    ? "Máy chủ GitHub tạm giới hạn yêu cầu tải xuống. Vui lòng thử lại sau ít phút."
                    : "GitHub temporarily rate-limited the download request. Please try again in a few minutes.";
            }

            return IsVi
                ? "Không thể kết nối tới máy chủ tải xuống. Vui lòng kiểm tra kết nối mạng."
                : "Could not connect to the download server. Please check your network connection.";
        }

        return exception.Message;
    }

    private static SetupLanguage DetectDefaultLanguage()
    {
        if (OperatingSystem.IsWindows())
        {
            return IsVietnameseLanguage(GetUserDefaultUILanguage())
                ? SetupLanguage.Vietnamese
                : SetupLanguage.English;
        }

        return CultureInfo.CurrentUICulture.Name.StartsWith("vi", StringComparison.OrdinalIgnoreCase)
            ? SetupLanguage.Vietnamese
            : SetupLanguage.English;
    }

    [LibraryImport("kernel32.dll")]
    private static partial ushort GetUserDefaultUILanguage();
}
