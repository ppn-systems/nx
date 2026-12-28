# Packages

## Cắt release

1. Mở bản Release draft (Release Drafter), kiểm tra nội dung, **Publish release** (tag `vX.Y.Z`).
2. `packages.yml` build 6 image và hai app song song, rồi deploy staging tự động.
3. Kiểm tra staging, sau đó chạy tay `deploy.yml` cho production.

## Build tay

Actions → **Packages** → Run workflow: `version` (không có `v`), và chọn phần cần dựng trong danh sách `build`. Build tay không deploy.

| Chọn | Dựng |
|:--|:--|
| `all` | Tất cả |
| `server` | Mọi image của server; đủ để chạy **Deploy** |
| `apps` | App Android và app Windows |
| `android`, `windows` | Chỉ app đó |
| Tên một image | Chỉ image đó |

Server và mọi app phải cùng một phiên bản. Các image của một phiên bản phải có đủ thì mới deploy được phiên bản đó.

## App Windows & Bộ cài đặt theo brand

Mỗi lần **Packages** chạy với `all`, `apps` hoặc `windows`, CI dựng song song cho tất cả brand (`nx` và mọi folder trong `brands/`):

- `<Brand>-<version>-windows-x64.msi` (bộ cài đặt chính chuẩn Windows Installer / WiX v5, cài Offline 100% qua `msiexec.exe` chính chủ của Microsoft; bao gồm giao diện đọc và chấp nhận Điều khoản sử dụng & Chính sách bảo vệ dữ liệu cá nhân song ngữ Việt/Anh, tùy chọn thư mục cài đặt mặc định `C:\Program Files\<Brand>`, và hỗ trợ cài âm thầm `/qn` cho doanh nghiệp / Group Policy / Intune).
- `<Brand>-Install.exe` (Native AOT gọn nhẹ dùng cho cài nhanh từ kênh `channel-stable` hoặc GitHub Releases: khi mở trực tiếp sẽ cho chọn phiên bản phát hành và phạm vi cài đặt `%LocalAppData%\Programs\<Brand>` hoặc `C:\Program Files\<Brand>`, hỗ trợ `--silent` / `--version <ver>` để cài tự động, `--apply-staged` để cập nhật trong app với rollback an toàn, và `--uninstall` để gỡ cài đặt mà vẫn giữ nguyên dữ liệu mã hóa).
- `<Brand>-<version>-windows-x64.zip` (gói portable kèm sẵn `<Brand>-Install.exe` để tự cập nhật trong app với cơ chế rollback tự động).
- Khi gỡ cài đặt (`--uninstall`), dữ liệu chat đã mã hóa của người dùng tại `%LocalAppData%\<Company>\<Product>` luôn được giữ nguyên.
- Khi release không phải prerelease, CI tự tạo manifest `<slug>-latest.json` và cập nhật lên release cố định `channel-stable` để client kiểm tra cập nhật không bị giới hạn rate limit của GitHub API.
- Để ký manifest bằng ECDSA P-256: chạy `python scripts/build-release-manifest.py --keygen`, lưu private key PEM vào secret `RELEASE_MANIFEST_SIGNING_KEY_PEM` và public key SPKI base64 vào `releasePublicKeySpkiBase64` trong `brands/<slug>/brand.json`.
- Để ký số Authenticode cho file Windows `.exe`: thêm cặp secret tùy chọn `WINDOWS_PFX_B64` (file `.pfx` dạng base64) và `WINDOWS_PFX_PASSWORD`.

## File APK cho Android

Mỗi lần **Packages** chạy với `all`, `apps` hoặc `android`, file `Nx-<version>-android.apk` được đưa lên trang Release `v<version>`:

- Build tay mà chưa có Release đó: workflow tự tạo một bản prerelease.
- Đã có Release đó: file cũ được thay bằng bản dựng từ commit đang chạy. Nếu Release còn là draft thì người ngoài chưa thấy file cho đến khi publish.
- Muốn dựng lại thì **bắt đầu một lần chạy mới**, không bấm *Re-run* một lần chạy cũ: bản dựng lại mang số thứ tự cũ, điện thoại đã cập nhật sẽ từ chối.

Cần làm một lần:

1. **Settings → Environments → New environment**, tên `release`. Ở *Deployment branches and tags* chọn *Selected branches and tags*, thêm nhánh `master` và tag `v*`. Nhờ vậy một nhánh khác không đọc được khóa ký.
2. Trong environment đó, thêm các secret:

| Secret | Bắt buộc | Nội dung |
|:--|:--|:--|
| `ANDROID_KEYSTORE_B64` | Có; thiếu thì không có APK, các phần khác vẫn chạy | File khóa ký, dạng base64 |
| `ANDROID_KEYSTORE_PASSWORD` | Có | Mật khẩu của file khóa |
| `GOOGLE_SERVICES_JSON_B64` | Không; thiếu thì APK không nhận được thông báo đẩy | `google-services.json` từ Firebase, dạng base64 (xem `push-providers.md`) |

Tạo khóa ký ở **một thư mục ngoài bản clone của repo** (tên khóa phải là `nx`). `keytool` có trong thư mục `bin` của JDK:

```bash
keytool -genkeypair -keystore nx-release.keystore -alias nx -keyalg RSA -keysize 4096 -validity 10000 -dname "CN=Nx"
```

Đổi file thành base64, trên Linux hoặc macOS:

```bash
base64 < nx-release.keystore | tr -d '\n'
```

Trên Windows (PowerShell):

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes("$PWD/nx-release.keystore"))
```

**Cất file khóa và mật khẩu ở nơi an toàn, ngoài GitHub.** Mất khóa hoặc đổi khóa thì điện thoại từ chối bản cập nhật: mọi người phải gỡ app cũ, và mất dữ liệu trên máy.

APK chỉ dành cho điện thoại ARM 64-bit, Android 7 trở lên. Ai xem được trang Release thì tải được file.

### Kiểm tra trước khi phát hành

APK được trim và biên dịch sẵn (AOT) toàn bộ, theo cấu hình Release trong `app/Nx.Android/Nx.Android.csproj`, nên điện thoại không phải biên dịch khi mở app.

Trước khi ký, job **Android APK starts** dựng cùng app đó cho máy ảo x86_64 và chạy `scripts/android-emulator-check.sh`. Job này chạy một lần cho mỗi thương hiệu được phát hành (`brand`), mỗi lần dựng đúng thương hiệu đó. Job này không có secret nào. Nó chỉ đạt khi:

- màn hình đầu được vẽ ra, có đủ tiếng Việt và tiếng Anh;
- bấm vào ô tên máy chủ thì bàn phím mở, gõ được, và nối tới một tên không tồn tại thì báo lỗi mạng;
- app vẫn chạy sau khi ra nền rồi quay lại;
- log không có lỗi làm sập app, và app không ghi lỗi nào vào `faults.log`;
- Firebase khởi động (dùng một `google-services.json` giả), và APK có thư viện SQLite.

Riêng CI (`ci.yml`) còn chạy tiếp `scripts/android-emulator-signin.py` trên cùng máy ảo: đăng nhập vào một `Nx.Host` chạy từ mã nguồn với PostgreSQL dùng một lần, tạo nhóm, gửi tin, buộc dừng app rồi mở lại. Bước này chỉ đạt khi vẫn còn đăng nhập, nhóm và tin nhắn còn trên màn hình, có `db.key`, `workspace.db` và `sessions.bin`, và không có tệp `.lost-key`. Khi phát hành (`packages.yml`) không chạy bước này.

Không đạt thì không có APK; app Windows và các image vẫn phát hành. Ảnh chụp màn hình và log nằm trong artifact của lần chạy (giữ 3 ngày): `android-emulator-check-<thương hiệu>` khi phát hành, `android-emulator-check` ở CI.

Những phần cần máy chủ hoặc điện thoại thật nên lần kiểm tra trước khi ký **không** có: ghim khóa máy chủ, đăng nhập, gói tin Nalix, kho dữ liệu SQLite, Android Keystore, nhận thông báo đẩy. CI kiểm các phần này trên máy ảo, trừ thông báo đẩy; Android Keystore chỉ được kiểm như máy ảo x86_64 có (không có StrongBox). Sau khi đổi Avalonia, Nalix, SQLite hoặc Firebase, hãy thử thông báo đẩy trên một điện thoại.

CI chạy cùng việc kiểm tra này khi `app/Nx.Android`, `app/Nx.Shell/Platform`, `socket/Nx.Socket.Sessions`, hai script, `ci.yml`, `packages.yml` hoặc `Directory.Packages.props` thay đổi.

Thời gian trên runner Linux của GitHub (đo ngày 28/12/2026): job kiểm tra mất khoảng 6 phút (cài workload dưới 1 phút, dựng khoảng 3 phút, máy ảo và kiểm tra khoảng 2 phút). Job ký APK chạy sau đó, ước chừng thêm 4–5 phút. Mỗi job này bị giới hạn 40 phút. Job của CI có thêm bước đăng nhập: khoảng 10 phút, giới hạn 25 phút.

## Tên image và tag

`ghcr.io/<owner>/nx-<service>` với tag `<version>`, `sha-<12 ký tự>`; thêm `latest` chỉ cho release không phải prerelease.

## Rollback production

Actions → **Deploy** → `target: production`, `version:` bản cũ (cần phê duyệt reviewer).

## Thêm service mới

Thêm tên vào `ALL_SERVICES` và danh sách chọn `build` trong `packages.yml`, thêm `deploy/docker/<name>.Dockerfile`, bỏ comment khối service trong `deploy/docker-compose.yml`.
