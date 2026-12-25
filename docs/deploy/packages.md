# Packages

## Cắt release

1. Mở bản Release draft (Release Drafter), kiểm tra nội dung, **Publish release** (tag `vX.Y.Z`).
2. `packages.yml` build 6 image song song, rồi deploy staging tự động.
3. Kiểm tra staging, sau đó chạy tay `deploy.yml` cho production.

## Build tay

Actions → **Packages** → Run workflow: `version` (không có `v`), `services` (`all` hoặc danh sách `host,sidecar,connector-zalo,connector-messenger,fcm,db-backup,android`). Build tay không deploy.

## File APK cho Android

Mỗi lần **Packages** chạy với `all` hoặc `android`, file `Nx-<version>-android.apk` được đưa lên trang Release `v<version>`. Build tay mà chưa có Release đó thì workflow tự tạo một bản prerelease. Chạy lại cùng version thì file cũ được thay.

Cần đặt một lần, ở **Settings → Secrets and variables → Actions → Repository secrets** (không phải secret của environment):

| Secret | Bắt buộc | Nội dung |
|:--|:--|:--|
| `ANDROID_KEYSTORE_B64` | Có; thiếu thì không có APK, các phần khác vẫn chạy | File khóa ký, dạng base64 |
| `ANDROID_KEYSTORE_PASSWORD` | Có | Mật khẩu của file khóa |
| `GOOGLE_SERVICES_JSON_B64` | Không; thiếu thì APK không nhận được thông báo đẩy | `google-services.json` từ Firebase, dạng base64 (xem `push-providers.md`) |

Tạo khóa ký (tên khóa phải là `nx`), chạy trên máy có Java:

```bash
keytool -genkeypair -keystore nx-release.keystore -alias nx -keyalg RSA -keysize 4096 -validity 10000 -dname "CN=Nx"
```

```bash
base64 < nx-release.keystore | tr -d '\n'
```

**Cất file khóa và mật khẩu ở nơi an toàn, ngoài GitHub.** Mất khóa hoặc đổi khóa thì điện thoại từ chối bản cập nhật: mọi người phải gỡ app cũ, và mất dữ liệu trên máy.

APK chỉ dành cho điện thoại ARM 64-bit, Android 7 trở lên. Ai xem được trang Release thì tải được file.

## Tên image và tag

`ghcr.io/<owner>/nx-<service>` với tag `<version>`, `sha-<12 ký tự>`; thêm `latest` chỉ cho release không phải prerelease.

## Rollback production

Actions → **Deploy** → `target: production`, `version:` bản cũ (cần phê duyệt reviewer).

## Thêm service mới

Thêm tên vào `ALL_SERVICES` trong `packages.yml`, thêm `deploy/docker/<name>.Dockerfile`, bỏ comment khối service trong `deploy/docker-compose.yml`.
