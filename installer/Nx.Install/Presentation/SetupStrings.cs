// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using Nx.Install.Domain;

namespace Nx.Install.Presentation;

/// <summary>The window's texts in Vietnamese and English. Short, and without parentheses.</summary>
internal sealed class SetupStrings(bool vietnamese, string product)
{
    private const ushort PrimaryLangVietnamese = 0x002A;

    internal static bool IsVietnameseLanguage(ushort langId) => (langId & 0x03FF) == PrimaryLangVietnamese;

    internal string Back => this.Pick("Quay lại", "Back");

    internal string Next => this.Pick("Tiếp tục", "Next");

    internal string Cancel => this.Pick("Hủy", "Cancel");

    internal string Close => this.Pick("Đóng", "Close");

    internal string Retry => this.Pick("Thử lại", "Try again");

    internal string Install => this.Pick("Cài đặt", "Install");

    internal string Done => this.Pick("Hoàn tất", "Finish");

    internal string LanguageTitle => this.Pick($"Cài đặt {product}", $"Set up {product}");

    internal string LanguageSubtitle => this.Pick("Chọn ngôn ngữ của bộ cài đặt.", "Choose the language of this setup.");

    internal string OptionsTitle => this.Pick("Phiên bản và tùy chọn", "Version and options");

    internal string OptionsSubtitle => this.Pick("Cài cho mọi người dùng của máy này.", "Installs for everyone on this computer.");

    internal string Version => this.Pick("Phiên bản", "Version");

    internal string Reload => this.Pick("Tải lại", "Reload");

    internal string LoadingVersions => this.Pick("Đang tải danh sách phiên bản...", "Loading versions...");

    internal string Prerelease => this.Pick("Thử nghiệm", "Prerelease");

    internal string InUse => this.Pick("Đang dùng", "Installed");

    internal string OlderVersion => this.Pick("Bản cũ có thể không kết nối được máy chủ.", "An older version may not connect to the server.");

    internal string Folder(string path) => this.Pick("Thư mục cài đặt: ", "Install folder: ") + path;

    internal string DesktopShortcut => this.Pick("Tạo lối tắt trên màn hình", "Create a desktop shortcut");

    internal string StartMenuShortcut => this.Pick("Tạo lối tắt trong menu Start", "Create a Start menu shortcut");

    internal string Agreement => this.Pick("Khi cài đặt, bạn đồng ý với ", "By installing you agree to the ");

    internal string Terms => this.Pick("Điều khoản sử dụng.", "Terms of use.");

    internal string VersionLine(string version) => version.Length == 0 ? string.Empty : $"{this.Version} {version.TrimStart('v', 'V')}";

    internal string SetupAlreadyOpen => this.Pick("Cửa sổ cài đặt đang mở nên bản cập nhật chưa được cài.", "Setup is already open, so the update was not installed.");

    internal string CannotOpen(string detail) => this.Pick("Không mở được cửa sổ cài đặt: ", "The setup window cannot open: ") + detail;

    internal string OtherEdition => this.Pick(
        $"Máy đã cài {product} bản khác. Gỡ bản đó, mở lại tệp MSI vừa tải, rồi cài đặt.",
        $"Another edition of {product} is installed. Uninstall it, open the MSI again, then install.");

    // A method, not a property: longer than a line of the window, it is said in a message of its own.
    internal string TooOld() => this.Pick(
        $"Máy này dùng Windows quá cũ nên không cài được {product}. Cần Windows 10 phiên bản 1607 trở lên. Hãy cập nhật Windows hoặc dùng máy khác.",
        $"This computer's Windows is too old for {product}. Windows 10 version 1607 or later is needed. Update Windows or use another computer.");

    internal string Refused => this.Pick("Bạn đã từ chối quyền quản trị.", "Administrator permission was refused.");

    internal string InstallingTitle => this.Pick($"Đang cài đặt {product}", $"Installing {product}");

    internal string UpdatingTitle => this.Pick($"Đang cập nhật {product}", $"Updating {product}");

    internal string CancelQuestion => this.Pick("Hủy cài đặt?", "Cancel the installation?");

    internal string KeepGoing => this.Pick("Cài tiếp", "Keep installing");

    internal string CancelInstall => this.Pick("Hủy cài đặt", "Cancel setup");

    internal string Cancelling => this.Pick("Đang hủy...", "Cancelling...");

    internal string FinishTitle => this.Pick("Đã cài xong", "Installed");

    internal string FinishText(string version) => this.Pick($"{product} {version} đã sẵn sàng.", $"{product} {version} is ready.");

    internal string Open => this.Pick($"Mở {product}", $"Open {product}");

    internal string UninstallTitle => this.Pick($"Gỡ {product}", $"Uninstall {product}");

    internal string UninstallQuestion => this.Pick($"Gỡ {product} khỏi máy này?", $"Remove {product} from this computer?");

    internal string DataStays => this.Pick("Dữ liệu trên máy này được giữ lại.", "The data on this computer stays.");

    internal string DeleteData => this.Pick("Xóa cả dữ liệu của tôi", "Delete my data too");

    internal string Uninstall => this.Pick("Gỡ cài đặt", "Uninstall");

    internal string RemovedTitle => this.Pick("Đã gỡ", "Removed");

    internal string RemovedText => this.Pick($"{product} đã được gỡ khỏi máy này.", $"{product} was removed from this computer.");

    internal string Stage(InstallProgress progress) => progress.Stage switch
    {
        InstallStage.Checking => this.Pick("Đang kiểm tra phiên bản...", "Checking the release..."),
        InstallStage.Downloading => this.Pick("Đang tải xuống...", "Downloading..."),
        InstallStage.Retrying => this.Pick($"Đang tải lại lần {progress.Attempt}...", $"Downloading again, attempt {progress.Attempt}..."),
        InstallStage.Verifying => this.Pick("Đang kiểm tra tệp...", "Checking the file..."),
        InstallStage.Extracting => this.Pick("Đang giải nén...", "Unpacking..."),
        InstallStage.Stopping => this.Pick("Đang đóng ứng dụng...", "Closing the app..."),
        InstallStage.Placing => this.Pick("Đang chép tệp...", "Copying files..."),
        InstallStage.RemovingEarlier => this.Pick("Đang gỡ bản cài cũ...", "Removing the earlier installation..."),
        InstallStage.Starting => this.Pick("Đang khởi động thử...", "Starting the new version..."),
        InstallStage.Registering => this.Pick("Đang đăng ký với Windows...", "Registering with Windows..."),
        InstallStage.Removing or _ => this.Pick("Đang gỡ...", "Removing..."),
    };

    internal string Transfer(InstallProgress progress) => progress.TotalBytes <= 0 || progress.DoneBytes <= 0
        ? string.Empty
        : string.Create(CultureInfo.InvariantCulture, $"{Megabytes(progress.DoneBytes):0.0} / {Megabytes(progress.TotalBytes):0.0} MB · {Megabytes(progress.BytesPerSecond):0.0} MB/s");

    internal static string Size(long bytes) => bytes <= 0
        ? string.Empty
        : string.Create(CultureInfo.InvariantCulture, $"{Megabytes(bytes):0.0} MB");

    internal string Error(InstallFailedException failure) => failure.Failure switch
    {
        InstallFailure.Network => this.Pick("Không kết nối được máy chủ tải về. Kiểm tra mạng rồi thử lại.", "The download server cannot be reached. Check the network and try again."),
        InstallFailure.NoPackage => this.Pick("Chưa có bản phát hành cho Windows.", "No release for Windows is published yet."),
        InstallFailure.VersionNotOffered => this.Pick($"Phiên bản {failure.Message} không còn được phát hành.", $"Version {failure.Message} is not available."),
        InstallFailure.ArchiveRejected => this.Pick("Tệp tải về không đúng với bản phát hành nên bị từ chối.", "The downloaded file does not match the release and was refused."),
        InstallFailure.DidNotStart => this.Pick("Bản mới không khởi động được. Đã khôi phục bản cũ.", "The new version did not start. The earlier one was restored."),
        InstallFailure.NeedsElevation => this.Pick("Cần chạy bằng quyền quản trị.", "Run this from an elevated prompt."),
        InstallFailure.ElevationRefused => this.Refused,
        InstallFailure.AlreadyRunning => this.Pick("Một lượt cài đặt hoặc gỡ khác đang chạy. Đợi xong rồi thử lại.", "Another installation or removal is running. Wait for it, then try again."),
        InstallFailure.NotRestored => this.Pick("Không khôi phục được bản cũ. Bản sao lưu ở: ", "The earlier version could not be restored. Its copy is at: ") + failure.Message,
        InstallFailure.NeedsMsi => this.Pick($"Hãy cài {product} từ tệp MSI rồi thử lại.", $"Install {product} from its MSI file, then try again."),
        InstallFailure.Unexpected or _ => this.Pick("Không hoàn tất được: ", "It did not finish: ") + failure.Message,
    };

    private static double Megabytes(double bytes) => bytes / (1024d * 1024d);

    private string Pick(string vi, string en) => vietnamese ? vi : en;
}
