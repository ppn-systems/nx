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

- `<Brand>-Setup.exe` (Native AOT web installer, tải bản mới nhất từ kênh `channel-stable`, tạo lối tắt Start Menu/Desktop, đăng ký Uninstall và hỗ trợ `--silent`, `--uninstall`).
- `<Brand>-<version>-windows-x64.zip` (gói portable kèm sẵn `<Brand>-Setup.exe` để tự cập nhật trong app với cơ chế rollback tự động).
- Khi gỡ cài đặt (`--uninstall`), dữ liệu chat đã mã hóa của người dùng tại `%LocalAppData%\<Company>\<Product>` luôn được giữ nguyên.
- Khi release không phải prerelease, CI tự tạo manifest `<slug>-latest.json` và cập nhật lên release cố định `channel-stable` để client kiểm tra cập nhật không bị giới hạn rate limit của GitHub API.
- Để ký manifest bằng ECDSA P-256: chạy `python scripts/build-release-manifest.py --keygen`, lưu private key PEM vào secret `RELEASE_MANIFEST_SIGNING_KEY_PEM` và public key SPKI base64 vào `releasePublicKeySpkiBase64` trong `brands/<slug>/brand.json`.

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

## Tên image và tag

`ghcr.io/<owner>/nx-<service>` với tag `<version>`, `sha-<12 ký tự>`; thêm `latest` chỉ cho release không phải prerelease.

## Rollback production

Actions → **Deploy** → `target: production`, `version:` bản cũ (cần phê duyệt reviewer).

## Thêm service mới

Thêm tên vào `ALL_SERVICES` và danh sách chọn `build` trong `packages.yml`, thêm `deploy/docker/<name>.Dockerfile`, bỏ comment khối service trong `deploy/docker-compose.yml`.
