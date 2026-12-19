# Triển khai Nx

## Packages

Mỗi service là một image Native AOT riêng trên GHCR (`ghcr.io/<owner>/nx-<service>`):
`nx-host`, `nx-sidecar`, `nx-connector-zalo`, `nx-connector-messenger`, `nx-fcm` và `nx-db-backup` (công cụ shell, không AOT).

## Khi nào build

Image **chỉ** được build khi publish một GitHub Release hoặc chạy tay `packages.yml` (`workflow_dispatch`). Không build ở mỗi push/PR (CI `ci.yml` chỉ build, test, kiểm tra Native AOT publish và build mobile head, không build image).

## Luồng triển khai

1. Publish release (draft từ Release Drafter) → `packages.yml` build 6 image → tự gọi `deploy.yml` với `target: staging`.
2. Production: chạy tay `deploy.yml` (`target: production`, `version`). Environment `production` yêu cầu reviewer phê duyệt.
3. `deploy.yml` SSH trực tiếp (key-only, host key đã ghim), cập nhật `.env`, `docker compose pull && up -d`, rồi health gate 120 s (mọi service `running`, không restart, `GET http://sidecar:8080/healthz` = 200). Connector chỉ chạy khi được liệt kê trong `NX_OMNICHANNEL_CONNECTORS` (`zalo`, `messenger`; mỗi connector một compose profile `connector-<tên>`); profile `push` (`fcm`) vẫn chưa được workflow khởi động. Connector bị bỏ khỏi danh sách sẽ bị dừng và xóa ở lần deploy kế tiếp; khi rollback, lựa chọn connector được khôi phục từ `.env` trước đó.

## Sao lưu

`db-backup` (compose profile `backup`) tạo dump PostgreSQL mã hóa bằng `age` mỗi ngày và `remote-deploy.sh` chạy thêm một bản trước mỗi lần deploy, đẩy lên bucket S3 riêng (khác bucket media). **Production từ chối deploy nếu thiếu cấu hình sao lưu**; staging tùy chọn. Release đầu tiên chứa `nx-db-backup` phải được deploy staging trước production, và không thể rollback về tag cũ hơn. `db-backup` chạy bằng uid 70: file định danh host mount `:ro` phải đọc được bởi uid 70. Chi tiết, quản lý khóa, khôi phục và diễn tập hằng quý: [restore.md](restore.md). Các khóa `NX_BACKUP_*`: [secrets-and-variables.md](secrets-and-variables.md).

## Sự cố và thông báo vi phạm dữ liệu

Quy trình xử lý sự cố, xác định phạm vi theo tổ chức bằng nhật ký hoạt động và mẫu thông báo trong 72 giờ: [breach-notification-runbook.md](breach-notification-runbook.md).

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

## Vai trò cơ sở dữ liệu

- Owner `nx` (superuser, mật khẩu `POSTGRES_PASSWORD`) chỉ được dùng bởi `postgres`, `postgres-roles-init` và `migrate-init`. Migration phải chạy bằng owner vì baseline tạo extension, role `nx_app` và bảng (`CREATE EXTENSION`/`CREATE ROLE` cần quyền cao); migration không được chứa DML trên bảng `FORCE ROW LEVEL SECURITY`.
- Role `nx_runtime` (không superuser, không `BYPASSRLS`, mật khẩu `NX_DB_RUNTIME_PASSWORD`) được dùng bởi `host`, `sidecar`, `connector-zalo`, `connector-messenger` và `fcm`; row-level security chỉ có hiệu lực với role này.
- Tạo secret: `openssl rand -base64 32 | tr -d '/+=\n'` (không chứa `;`, `=` hoặc dấu nháy vì được ghép vào connection string).
- Thứ tự khởi động: `postgres` → `postgres-roles-init` → `migrate-init` → `host` / satellites.
- Nếu `NX_ENVIRONMENT` khác `Development` và role là superuser/`BYPASSRLS`, `host`, `connector-zalo`, `connector-messenger` và `fcm` từ chối chạy (mã thoát 78, log `Critical` chỉ chứa tên role); `sidecar` không thoát mà chỉ để webhook Messenger tắt (presign và `/healthz` vẫn chạy). Development (`docker-compose.dev.yml`) vẫn dùng superuser `nx` và chỉ cảnh báo.
- Kiểm tra thủ công: `docker compose exec postgres psql -U nx -d nx -c "select rolname, rolsuper, rolbypassrls from pg_roles where rolname in ('nx','nx_runtime')"`.

## Gộp migration thành một baseline

- Các script `0001`–`0013` đã được gộp thành `0001_baseline.sql`; migration kế tiếp là `0003_<tên>.sql`. Baseline và mọi script đã ghi nhận không bao giờ được sửa (runner so checksum Keccak-256 và từ chối script đã đổi).
- **Cơ sở dữ liệu đã chạy các script cũ bị từ chối**: `migrate-init` thoát mã `1` và log `Critical` "Migration failed (LegacyMigrationHistoryException); exiting." vì `schema_migrations` có các phiên bản cũ mà không có `0001_baseline.sql`. Không có dữ liệu nào bị thay đổi.
- Bước vận hành (mất dữ liệu, chỉ dùng khi chưa có dữ liệu thật):
  - Dev: `docker compose -f deploy/docker-compose.dev.yml down`, rồi `docker volume rm nx_nx_postgres_data nx_nx_seaweedfs_data`, rồi `docker compose -f deploy/docker-compose.dev.yml up -d` (xóa luôn đối tượng S3 vì chúng chỉ được tham chiếu từ các dòng DB đã mất).
  - Staging/khác: dừng `host` và các satellite, xóa volume PostgreSQL (hoặc `DROP DATABASE` rồi `CREATE DATABASE`) và dọn bucket, rồi chạy lại `migrate-init`.
- Giả định: sản phẩm chưa từng triển khai production.

## Khóa định danh của host

- Volume `nx_host_identity` mount tại `/var/lib/nx/identity`; `NX_CERT_PATH=/var/lib/nx/identity/host.cert` (khóa riêng) và `host.public` (khóa công khai). Ngoài Development, `Nx.Host` bắt buộc `NX_CERT_PATH` là đường dẫn tuyệt đối.
- Không bao giờ chạy `docker compose down -v`.
- Sao lưu: `docker run --rm -v nx_nx_host_identity:/src:ro -v "$PWD":/out alpine tar -C /src -czf /out/nx-host-identity.tgz .` rồi mã hóa trước khi lưu.
- Mất khóa = mọi client phải tin cậy lại và phải cập nhật `ADMIN_SERVER_PUBLIC_KEY`.

## Triển khai lần đầu sau thay đổi này

- Thêm secret `NX_DB_RUNTIME_PASSWORD` vào từng GitHub Environment trước lần deploy đầu tiên.
- Lần deploy đầu tạo khóa mới trong volume rỗng (log cảnh báo `server identity key file ... does not exist`). Để giữ khóa hiện tại, sao chép khóa cũ vào volume trước khi khởi động `host`; đường dẫn khóa mặc định trong container cũ chưa được xác minh (**Suspected**), hãy xem dòng log `identity-auto-generated path=...` và so sánh `ServerPublicKeyHex` với khóa đang được pin. Nếu khóa đổi, cập nhật `ADMIN_SERVER_PUBLIC_KEY`.
- Rollback về tag cũ hơn thay đổi này không được hỗ trợ: image `host` cũ bỏ qua `NX_MIGRATE_ONLY`. `remote-deploy.sh` giới hạn `compose up` bằng `NX_DEPLOY_UP_TIMEOUT` (mặc định 300 giây) và báo lỗi rõ ràng thay vì treo.

## Rollback

- Tự động: nếu health gate thất bại, `deploy/remote-deploy.sh` khôi phục `.env.previous` (tag cũ) và job báo lỗi.
- Thủ công: chạy `deploy.yml` với `version` cũ.

## Thiết lập lần đầu

- `cloudflare-tunnel.md` — tunnel và hostname cho lưu lượng ứng dụng.
- `host-hardening.md` — bootstrap host, sshd key-only, firewall, fail2ban, dòng `known_hosts`.
- `secrets-and-variables.md` — toàn bộ secret/variable.
- `messenger-webhook.md` — bật webhook Messenger và connector Messenger.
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
