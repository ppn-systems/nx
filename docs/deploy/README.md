# Triển khai Nx

## Packages

Mỗi service là một image Native AOT riêng trên GHCR (`ghcr.io/<owner>/nx-<service>`):
`nx-host`, `nx-sidecar`, `nx-connector-zalo`, `nx-connector-messenger` (`nx-fcm` dành riêng, chưa có).

## Khi nào build

Image **chỉ** được build khi publish một GitHub Release hoặc chạy tay `packages.yml` (`workflow_dispatch`). Không build ở mỗi push/PR (CI `ci.yml` chỉ build/test).

## Luồng triển khai

1. Publish release (draft từ Release Drafter) → `packages.yml` build 4 image → tự gọi `deploy.yml` với `target: staging`.
2. Production: chạy tay `deploy.yml` (`target: production`, `version`). Environment `production` yêu cầu reviewer phê duyệt.
3. `deploy.yml` SSH qua Cloudflare Access, cập nhật `.env`, `docker compose pull && up -d`, rồi health gate 120 s (mọi service `running`, không restart, `GET http://sidecar:8080/healthz` = 200).

## Rollback

- Tự động: nếu health gate thất bại, `deploy/remote-deploy.sh` khôi phục `.env.previous` (tag cũ) và job báo lỗi.
- Thủ công: chạy `deploy.yml` với `version` cũ.

## Thiết lập lần đầu

- `cloudflare-tunnel.md` — tunnel, hostname, Access, bootstrap host.
- `secrets-and-variables.md` — toàn bộ secret/variable.
- Tạo environment và nhập giá trị:

```bash
scripts/gh-bootstrap-environments.sh --env both            # hỏi từng giá trị (secret ẩn)
scripts/gh-bootstrap-environments.sh --env staging --only-required
scripts/gh-bootstrap-environments.sh --list                # chỉ in tên
```

Script yêu cầu `gh` đã đăng nhập; bỏ trống = bỏ qua; không bao giờ in giá trị.

Chi tiết release/image: `packages.md`. Push (FCM/APNs/WNS): `push-providers.md`.
