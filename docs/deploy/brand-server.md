# Server riêng cho một thương hiệu (`sto`)

Một khách hàng có server riêng dùng một GitHub environment riêng (`sto`). `deploy.yml` luôn được chạy tay cho environment này; release chỉ tự deploy `staging`. Luật sao lưu giống production (mọi environment trừ `staging`). Image không mang thương hiệu: cùng sáu image chạy cho mọi server.

## Trước khi bắt đầu

- **Mọi secret là mới cho từng environment.** Không sao chép mật khẩu, khóa SSH, token tunnel hay khóa mã hóa của environment khác.
- **Không tên nào mà `scripts/gh-bootstrap-environments.sh --list` in ra được tồn tại ở cấp repository** (Settings → Secrets and variables → Actions, mục Repository): environment thiếu một secret hay variable sẽ âm thầm dùng giá trị cùng tên của repository.
- Server có định danh mới. Chuyển một tổ chức đang chạy sang server này cần database, file và volume `nx_host_identity` của nó ([restore.md](restore.md)), không chỉ đổi DNS.

## Các bước

1. **Host:** làm theo [host-hardening.md](host-hardening.md) (user deploy, firewall, dòng `known_hosts`). Tạo khóa SSH riêng: `ssh-keygen -t ed25519 -N "" -f nx-deploy-sto -C nx-deploy-sto`. Nửa công khai `nx-deploy-sto.pub` vào `authorized_keys` của user deploy trên server; nửa bí mật `nx-deploy-sto` chỉ vào secret `DEPLOY_SSH_KEY`.
2. **Tunnel** (xem [cloudflare-tunnel.md](cloudflare-tunnel.md)): tạo tunnel riêng, với các public hostname:
   - đúng `defaultServerHost` trong `brands/<slug>/brand.json` (`sto`: `api.sto.asia`) → `http://host:57300` (bật WebSockets). App của thương hiệu mở đúng tên này; tên khác thì người dùng phải tự nhập.
   - `files.<domain>` → `http://sidecar:8080`.
3. **GitHub environment:** `scripts/gh-bootstrap-environments.sh --env sto` (hỏi từng giá trị), rồi thêm required reviewers trong Settings → Environments. Ở câu hỏi `DEPLOY_SSH_KEY`, nhập **đường dẫn** file khóa bí mật (không dán nội dung); cũng có thể dán cả khóa vào secret này trên trang Settings → Environments → `sto` của GitHub.

| Mục | Cần nhập |
|:--|:--|
| Bảy khóa bắt buộc | `DEPLOY_HOST`, `DEPLOY_USER`, `DEPLOY_SSH_KEY`, `POSTGRES_PASSWORD`, `NX_DB_RUNTIME_PASSWORD` (secret); `DEPLOY_PATH`, `DEPLOY_SSH_KNOWN_HOSTS` (variable) |
| Owner đầu tiên | `NX_BOOTSTRAP_ORGANIZATION_SLUG`, `NX_BOOTSTRAP_ORGANIZATION_NAME`, `NX_BOOTSTRAP_OWNER_EMAIL`, `NX_BOOTSTRAP_OWNER_NAME` (variable); `NX_BOOTSTRAP_OWNER_PASSWORD` (secret, xóa sau lần đăng nhập đầu) |
| Tunnel | `CLOUDFLARE_TUNNEL_TOKEN` (secret) |
| File | `NX_STORAGE_TICKET_SECRET`, `NX_S3_ACCESS_KEY`, `NX_S3_SECRET_KEY` (secret); `NX_SIDECAR_PUBLIC_URL=https://files.<domain>`, `NX_S3_ENDPOINT`, `NX_S3_BUCKET` (variable). Kho tự host: `NX_SELF_HOST_STORAGE=true` và thêm hostname cho kho, xem [README](README.md#self-host-object-storage-seaweedfs). Tệp của hồ sơ nhân viên: `NX_STORAGE_ENCRYPTED_AT_REST=true` chỉ khi kho mã hóa dữ liệu lưu (R2: có; kho tự host của repository: không) |
| Connector (nếu dùng) | `NX_OMNICHANNEL_CONNECTORS` (`zalo`, `messenger`); Zalo: `NX_OMNI_SECRET_KEY`; Messenger: `NX_PAGE_TOKEN_KEY` và [messenger-webhook.md](messenger-webhook.md) |
| Push (nếu dùng) | khóa của FCM, APNs, WNS: [push-providers.md](push-providers.md) |
| Sao lưu (nên có) | đủ cả năm `NX_BACKUP_AGE_RECIPIENT`, `NX_BACKUP_S3_ENDPOINT`, `NX_BACKUP_S3_BUCKET`, `NX_BACKUP_S3_ACCESS_KEY`, `NX_BACKUP_S3_SECRET_KEY`, hoặc không khóa nào: [restore.md](restore.md) |

Định dạng và cách sinh từng giá trị: [secrets-and-variables.md](secrets-and-variables.md) (cột của `production`).

4. **Deploy:** Actions → Deploy → `target: sto`, `version` là một bản đã release.
5. **Kết nối đầu tiên:** trang tóm tắt của run ghi khóa công khai của server (nếu log của lần khởi động có). Người kết nối đầu tiên so khóa app hiển thị với khóa này trước khi xác nhận.

## App, portal và server

- App, portal và server phải **cùng một phiên bản**: wire version được so bằng nhau tuyệt đối.
- `deploy-admin.yml` không deploy portal cho `sto`. Portal đặt ở domain khác chỉ kết nối được khi origin của nó có trong `NX_WS_ALLOWED_ORIGINS` (để trống thì host không kiểm tra origin; app native không bị ảnh hưởng).

## File `.environment` trên server

`remote-deploy.sh` ghi tên environment vào `<DEPLOY_PATH>/.environment` và từ chối trước khi thay đổi `.env`, container hay image khi:

- file này ghi tên environment khác;
- chưa có file nhưng đã có một bản cài (`.env.previous` không rỗng, hoặc `.env` có image tag) và tên không phải `staging`/`production`;
- host đang có container của compose project `nx` từ một thư mục khác.

Lỗi này thường có nghĩa `DEPLOY_HOST` hoặc `DEPLOY_PATH` trỏ nhầm server: kiểm tra trước. Khi bị từ chối, `.env`, container và image chưa đổi, nhưng các file stack trong thư mục đó (compose, script) **đã bị thay** bằng bản vừa deploy: deploy lại đúng environment của bản cài trước khi chạy gì bằng tay. Chỉ khi **chủ đích** giao bản cài cho environment khác mới sửa trên server:

- `rm <DEPLOY_PATH>/.environment` — sau đó chỉ `staging` hoặc `production` (hoặc một thư mục chưa cài gì) được nhận;
- giao cho một tên khác: `echo <tên> > <DEPLOY_PATH>/.environment`.

Nếu bị từ chối vì thư mục cài đặt đã được chuyển, chạy `docker compose -p nx down` trên server (**không** thêm `-v`) rồi deploy lại.

Xóa container của một bản cài khác không xóa volume `nx_*` của nó (database, định danh), nên một server chỉ chứa một bản cài.

## Thương hiệu tiếp theo

Thêm một tên (chữ thường, số, `-`, tối đa 32 ký tự) vào `options` của `target` trong `.github/workflows/deploy.yml`, rồi làm lại các bước trên.
