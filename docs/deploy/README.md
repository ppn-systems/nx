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

## Self-host object storage (SeaweedFS)

SaaS dùng Cloudflare R2 (không cần gì thêm). Self-host một node: đặt `NX_SELF_HOST_STORAGE=true` trong `.env` trên host (hoặc variable cùng tên) để `remote-deploy.sh` bật compose profile `self-host-storage`, chạy `object-storage` (SeaweedFS, không publish cổng) và `object-storage-init` (tạo bucket private `NX_S3_BUCKET`, idempotent).

- `NX_S3_ENDPOINT=http://object-storage:8333`, `NX_S3_PUBLIC_ENDPOINT=https://files-<env>.<domain>`, `NX_S3_REGION=us-east-1`, `NX_S3_FORCE_PATH_STYLE=true`.
- `NX_S3_ACCESS_KEY` / `NX_S3_SECRET_KEY` là identity S3 của SeaweedFS (file cấu hình được sinh trong tmpfs lúc khởi động).
- Ingress `files-<env>.<domain>` → `http://object-storage:8333`: xem `cloudflare-tunnel.md`.
- Dữ liệu object storage cũ (nếu có): sao chép bằng bất kỳ công cụ S3 sync nào.
- Lưu ý: workflow `deploy.yml` chỉ chuyển các key đã khai báo vào `.env`; thêm `NX_SELF_HOST_STORAGE=true` trực tiếp vào `.env` trên host cho tới khi workflow được cập nhật.

## Dev stack (chỉ để phát triển)

- `deploy/docker-compose.yml` là stack production/staging — không chạy ở máy local.
- `deploy/docker-compose.dev.yml` chỉ dành cho phát triển (PostgreSQL + SeaweedFS với thông tin đăng nhập tạm): `docker compose -f deploy/docker-compose.dev.yml up -d` (chạy từ thư mục gốc repo).
- Nếu trước đây bạn chạy `docker-compose.yml` ở thư mục gốc từ thư mục clone tên `nx`, dữ liệu dev được giữ nguyên (project name vẫn là `nx`); nếu thư mục clone có tên khác, volume mới sẽ rỗng — volume cũ xóa bằng `docker volume rm <tên_thư_mục>_nx_postgres_data <tên_thư_mục>_nx_seaweedfs_data`.
- Trước khi pull: chạy `docker compose down` (không `-v`) với file gốc cũ, hoặc sau khi pull chỉ cần `docker compose -f deploy/docker-compose.dev.yml up -d` (cùng project `nx`, container được tạo lại tại chỗ).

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

Chi tiết release/image: `packages.md`. Push (FCM/APNs/WNS): `push-providers.md`. Cổng quản trị (Cloudflare Pages, `deploy-admin.yml`): `admin-portal.md`.

## PostgreSQL: prepared statements và connection pooler

- `Nx.Host` và các satellite tự động chuẩn bị (prepare) câu lệnh SQL lặp lại: `Max Auto Prepare=64`, `Auto Prepare Min Usages=5`.
- Compose đi kèm kết nối thẳng tới PostgreSQL, nên không cần thay đổi gì.
- Nếu đặt PgBouncer hoặc pooler khác ở chế độ transaction phía trước PostgreSQL: đặt `NX_POSTGRES_MAX_AUTO_PREPARE=0` cho `Nx.Host`, và thêm `;Max Auto Prepare=0` vào `NX_POSTGRES_CONNECTION_STRING` của các satellite. Biến tùy chọn `NX_POSTGRES_AUTO_PREPARE_MIN_USAGES` (2..1000) chỉnh ngưỡng prepare cho `Nx.Host`.
- Khóa viết trong connection string luôn thắng biến môi trường.
- Sau khi chạy migration schema, khởi động lại các satellite cùng với host để plan đã cache được tạo lại.
