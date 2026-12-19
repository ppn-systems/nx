# Packages

## Cắt release

1. Mở bản Release draft (Release Drafter), kiểm tra nội dung, **Publish release** (tag `vX.Y.Z`).
2. `packages.yml` build 6 image song song, rồi deploy staging tự động.
3. Kiểm tra staging, sau đó chạy tay `deploy.yml` cho production.

## Build tay

Actions → **Packages** → Run workflow: `version` (không có `v`), `services` (`all` hoặc danh sách `host,sidecar,connector-zalo,connector-messenger,fcm,db-backup`). Build tay không deploy.

## Tên image và tag

`ghcr.io/<owner>/nx-<service>` với tag `<version>`, `sha-<12 ký tự>`; thêm `latest` chỉ cho release không phải prerelease.

## Rollback production

Actions → **Deploy** → `target: production`, `version:` bản cũ (cần phê duyệt reviewer).

## Thêm service mới

Thêm tên vào `ALL_SERVICES` trong `packages.yml`, thêm `deploy/docker/<name>.Dockerfile`, bỏ comment khối service trong `deploy/docker-compose.yml`.
