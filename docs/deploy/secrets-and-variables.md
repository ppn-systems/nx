# Secrets và Variables

**Quy tắc:** **Secret** = bất cứ thứ gì cấp quyền truy cập hoặc giải mã dữ liệu (khóa, token, mật khẩu). **Variable** = cấu hình không nhạy cảm (hostname, id, tên bucket, cờ bật/tắt).

Nhập tự động bằng `scripts/gh-bootstrap-environments.sh` (xem `README.md`). `scripts/gh-bootstrap-environments.sh --list` in đúng danh sách tên dưới đây.

**Sao lưu (`NX_BACKUP_*`, 12 khóa):** ba Secret (`NX_BACKUP_AGE_RECIPIENT`, `NX_BACKUP_S3_ACCESS_KEY`, `NX_BACKUP_S3_SECRET_KEY`) và chín Variable. `NX_BACKUP_AGE_RECIPIENT` chỉ chứa public key nhưng vẫn là **Secret có chủ đích**: một khóa riêng dán nhầm không được nằm trong Variable hiển thị công khai. Năm khóa bắt buộc (`…_AGE_RECIPIENT`, `…_S3_ENDPOINT`, `…_S3_BUCKET`, `…_S3_ACCESS_KEY`, `…_S3_SECRET_KEY`) **bật cả bộ hoặc bỏ cả bộ**: production nên có đủ bộ (khuyến nghị mạnh; bỏ trống cả bộ thì deploy chỉ cảnh báo và chạy không sao lưu, thiếu một phần thì từ chối trước khi SSH); staging có thể bỏ trống (không có dịch vụ `db-backup`, không sao lưu). Cửa sổ lưu giữ tối đa tính từ các khóa `NX_BACKUP_KEEP_*` (xem `restore.md`). Cùng cấu hình này bật **nhật ký xóa dữ liệu** dùng để xóa lại sau khi khôi phục; không cần thêm biến nào. Hướng dẫn khôi phục: `restore.md`.

CI và deploy-admin restore NuGet chỉ từ nuget.org (kể cả Nalix.*), không cần token GitHub Packages.

## Tính năng tuỳ chọn: thiếu khóa thì chỉ tắt tính năng đó

Chỉ **bảy khóa lõi** là bắt buộc để deploy: `DEPLOY_HOST`, `DEPLOY_USER`, `DEPLOY_SSH_KEY`, `DEPLOY_PATH`, `DEPLOY_SSH_KNOWN_HOSTS`, `POSTGRES_PASSWORD`, `NX_DB_RUNTIME_PASSWORD`. Thiếu khóa nào khác thì tính năng tương ứng bị tắt, phần còn lại vẫn deploy và chạy; `deploy.yml` in `::warning::` nêu tên tính năng và tên khóa còn thiếu (không bao giờ in giá trị), qua `deploy/resolve-features.sh`. Giá trị **sai định dạng** vẫn làm deploy thất bại.

Mỗi connector cần **cả hai**: khóa của nó và tên của nó trong `NX_OMNICHANNEL_CONNECTORS` (`zalo` với `NX_OMNI_SECRET_KEY`, `messenger` với `NX_PAGE_TOKEN_KEY`). Có khóa mà danh sách không nêu tên thì connector không chạy; deploy vẫn thành công và in `::warning::` nêu biến và giá trị cần thêm.

| Tính năng | Khóa cần có | Khi thiếu |
|:--|:--|:--|
| File (ảnh, video, tệp) | `NX_STORAGE_TICKET_SECRET`, `NX_SIDECAR_PUBLIC_URL`, `NX_S3_ENDPOINT`, `NX_S3_BUCKET`, `NX_S3_ACCESS_KEY`, `NX_S3_SECRET_KEY` | Tắt cả nhóm (cả `NX_SELF_HOST_STORAGE`): không tải lên/tải xuống được; connector giữ attachment ở dạng placeholder |
| Zalo | `NX_OMNI_SECRET_KEY` (khi `NX_OMNICHANNEL_CONNECTORS` có `zalo`) | `zalo` bị loại khỏi danh sách connector; container bị dừng và xóa |
| Messenger | `NX_PAGE_TOKEN_KEY` (khi danh sách có `messenger`) | `messenger` bị loại khỏi danh sách connector; container bị dừng và xóa |
| Webhook Messenger | `FACEBOOK_APP_SECRET`, `FACEBOOK_VERIFY_TOKEN` | Route webhook không được mở (không bao giờ chạy khi không kiểm tra chữ ký); `FACEBOOK_APP_SECRET_PREVIOUS` cũng bị bỏ |
| Push FCM (Android/iOS) | `FCM_PROJECT_ID`, `FCM_SERVICE_ACCOUNT_JSON_B64` | Provider FCM tắt |
| Push APNs | `APNS_AUTH_KEY_P8_B64`, `APNS_KEY_ID`, `APNS_TEAM_ID`, `APNS_BUNDLE_ID` | Provider APNs tắt |
| Push WNS | `WNS_CLIENT_ID`, `WNS_CLIENT_SECRET` | Provider WNS tắt; nếu không provider nào đủ khóa thì service `fcm` không chạy |
| Truy cập từ bên ngoài | `CLOUDFLARE_TUNNEL_TOKEN` | Service `cloudflared` không chạy: server chỉ truy cập được trong mạng compose |
| Tổ chức đầu tiên | `NX_BOOTSTRAP_ORGANIZATION_SLUG`, `NX_BOOTSTRAP_OWNER_EMAIL`, `NX_BOOTSTRAP_OWNER_PASSWORD` | Trên database mới không ai đăng nhập được; host ghi cảnh báo khi khởi động |

**Sau lần khởi động đầu tiên**, với cùng slug, các giá trị `NX_BOOTSTRAP_*` không tạo thêm tài khoản nào: `host` chỉ tạo owner khi tổ chức có slug đó chưa từng có thành viên, kể cả khi e-mail của owner đầu tiên đã đổi hoặc đã bị xóa. **Đổi hoặc gõ sai `NX_BOOTSTRAP_ORGANIZATION_SLUG` khi e-mail và mật khẩu owner còn được đặt sẽ tạo một tổ chức mới kèm một owner dùng e-mail và mật khẩu đó.** Không đổi slug sau lần khởi động đầu, và nên xóa `NX_BOOTSTRAP_OWNER_PASSWORD` khỏi GitHub Environment: `deploy.yml` không bắt buộc giá trị này, và lần deploy sau sẽ ghi giá trị rỗng lên host. Giữ `NX_BOOTSTRAP_ORGANIZATION_SLUG` để `host` tiếp tục cập nhật quyền của các role hệ thống cho tổ chức đó khi khởi động. Muốn thêm owner cho một tổ chức đã có thành viên, người vận hành dùng `NX_BOOTSTRAP_ADD_OWNER=true` cho đúng một lần khởi động, trực tiếp trên host ([restore.md](restore.md), bước 12); `deploy.yml` không truyền biến này.

## Environment của khách hàng (`sto`)

Dùng cùng danh sách tên và cùng luật như `production`, với giá trị mới cho từng environment; không tên nào được tồn tại ở cấp repository. Các bước: [brand-server.md](brand-server.md).

## Do deploy.yml tự tính (không bao giờ đặt tay)

`NX_IMAGE_TAG` được `deploy.yml` tính tự động từ phiên bản release (input `version`) và ghi vào `.env` trên host; không tạo nó thành secret/variable và không đặt tay.

| Name | Secret or Variable | Required now / Reserved (feature) | Used by (workflow/service) | How to obtain/generate | Example format |
|:--|:--|:--|:--|:--|:--|
| `NX_IMAGE_TAG` | Computed (không đặt) | Required now | deploy.yml → compose | Lấy từ input `version` của deploy | `1.2.3` |

## Environment `staging`

Cấu hình riêng cho từng environment (staging và production dùng tunnel, database, bucket và khóa khác nhau).

### Secrets

| Name | Secret or Variable | Required now / Reserved (feature) | Used by (workflow/service) | How to obtain/generate | Example format |
|:--|:--|:--|:--|:--|:--|
| `DEPLOY_HOST` | Secret | Required now | deploy.yml | Hostname hoặc IP của host deploy (SSH trực tiếp); khác nhau theo environment | `deploy-staging.example.com` |
| `DEPLOY_PORT` | Secret | Optional (mặc định `22`) | deploy.yml | Cổng SSH nếu đổi khỏi 22 (xem `host-hardening.md`); khi khác 22, dòng `known_hosts` dùng dạng `[host]:port` | `22` |
| `DEPLOY_USER` | Secret | Required now | deploy.yml | User deploy trên host (thuộc nhóm `docker`, không có sudo) | `deploy` |
| `DEPLOY_SSH_KEY` | Secret | Required now | deploy.yml | `ssh-keygen -t ed25519 -f nx-deploy-<env> -C nx-deploy-<env>`; **một khóa riêng cho mỗi environment**; public key vào `authorized_keys` của user deploy | `-----BEGIN OPENSSH PRIVATE KEY-----…` |
| `CLOUDFLARE_TUNNEL_TOKEN` | Secret | Optional (truy cập từ bên ngoài) | service `cloudflared` | Zero Trust → Networks → Tunnels → tunnel của environment → Install connector | `eyJhIjoi…` |
| `GHCR_PULL_TOKEN` | Secret | Optional | deploy.yml (docker login trên host) | Mặc định deploy dùng `GITHUB_TOKEN` ngắn hạn (`packages: read`). Chỉ đặt PAT classic `read:packages` nếu GHCR trả `denied`: trước hết cấp quyền Read cho repository ở mỗi package (Package settings → Manage Actions access), nếu vẫn không được thì dùng PAT | `ghp_…` |
| `POSTGRES_PASSWORD` | Secret | Required now | postgres, postgres-roles-init, migrate-init | `openssl rand -base64 32 | tr -d '/+=\n'` | 32+ ký tự |
| `NX_DB_RUNTIME_PASSWORD` | Secret | Required now | host, sidecar, connector-zalo, connector-messenger, fcm, postgres-roles-init | `openssl rand -base64 32 | tr -d '/+=\n'` | 32+ ký tự |
| `NX_STORAGE_TICKET_SECRET` | Secret | Optional (tính năng File) | host, sidecar | `openssl rand -base64 48` | base64 ≥ 32 byte |
| `NX_S3_ACCESS_KEY` | Secret | Optional (tính năng File) | sidecar, connector-zalo, connector-messenger | R2 → Manage API tokens (S3 compatible) | `a1b2…` |
| `NX_S3_SECRET_KEY` | Secret | Optional (tính năng File) | sidecar, connector-zalo, connector-messenger | Cùng bước tạo access key | chuỗi 64 hex |
| `NX_BOOTSTRAP_OWNER_PASSWORD` | Secret | Optional (cần cho lần deploy đầu tiên) | host (bootstrap tổ chức đầu tiên) | Tự đặt, mạnh; đổi sau lần đăng nhập đầu | 16+ ký tự |
| `NX_OMNI_SECRET_KEY` | Secret | Optional (cần cho connector `zalo`) | connector-zalo | `openssl rand -base64 32` (32 byte ngẫu nhiên) | base64 44 ký tự |
| `FACEBOOK_APP_SECRET` | Secret | Optional (omnichannel) | sidecar | Meta for Developers → App settings → Basic | hex 32 ký tự |
| `FACEBOOK_APP_SECRET_PREVIOUS` | Secret | Optional (omnichannel) | sidecar | Bí mật cũ giữ trong lúc xoay vòng; xóa sau khi Meta đã chuyển sang bí mật mới | hex 32 ký tự |
| `FACEBOOK_VERIFY_TOKEN` | Secret | Optional (omnichannel) | sidecar (webhook verify) | Tự đặt chuỗi ngẫu nhiên, nhập cùng giá trị trong cấu hình webhook Meta | `openssl rand -hex 16` |
| `NX_PAGE_TOKEN_KEY` | Secret | Optional (cần cho connector `messenger`) | host, connector-messenger | `openssl rand -base64 32` (32 byte ngẫu nhiên); khác `NX_OMNI_SECRET_KEY`; đổi khóa thì token Page đã lưu không đọc được, phải kết nối lại từng Page | base64 44 ký tự |
| `NX_CHANNEL_PROXY_KEY` | Secret | Optional (proxy có user và mật khẩu) | host, connector-zalo | `openssl rand -base64 32` (32 byte ngẫu nhiên); khác `NX_OMNI_SECRET_KEY` và `NX_PAGE_TOKEN_KEY`; đổi hoặc mất khóa thì phải nhập lại mật khẩu từng proxy | base64 44 ký tự |
| `NX_STAFF_RECORD_KEY` | Secret | Optional (cần để nhập và xem số CCCD/hộ chiếu, mã số thuế, số tài khoản, lương trong hồ sơ nhân viên) | host | `openssl rand -base64 32` (32 byte ngẫu nhiên); khác mọi khóa khác; mất hoặc đổi khóa thì các giá trị đã lưu không đọc được (xem `restore.md`) | base64 44 ký tự |
| `FCM_SERVICE_ACCOUNT_JSON_B64` | Secret | Optional (push FCM) | Nx.FCM | Xem `push-providers.md` | base64 một dòng |
| `APNS_AUTH_KEY_P8_B64` | Secret | Optional (push APNs) | Nx.FCM | Xem `push-providers.md` | base64 một dòng |
| `WNS_CLIENT_SECRET` | Secret | Optional (push WNS) | Nx.FCM | Xem `push-providers.md` | chuỗi do Microsoft cấp |
| `CLOUDFLARE_API_TOKEN` | Secret | Required for admin portal | deploy-admin.yml | Cloudflare → My Profile → API Tokens → chỉ quyền `Account · Cloudflare Pages · Edit` (xem `admin-portal.md`) | `xxxxxxxx…` (40 ký tự) |
| `CLOUDFLARE_ACCOUNT_ID` | Secret | Required for admin portal | deploy-admin.yml | Cloudflare dashboard → Workers & Pages → Account ID | chuỗi hex 32 ký tự |
| `NX_BACKUP_AGE_RECIPIENT` | Secret | Optional (bật cả bộ hoặc không bật) | db-backup, deploy/backup/check-config.sh | Chạy `age-keygen -o nx-backup.key` trên máy offline của chủ sở hữu; chỉ dán dòng `age1…` (public key, 1–3 giá trị cách nhau bằng dấu phẩy) vào đây. **Khóa riêng `AGE-SECRET-KEY-…` không bao giờ được đưa lên GitHub hay server** (guard từ chối). Là Secret có chủ đích để không ai dán nhầm khóa riêng vào Variable hiển thị công khai | `age1exampleexampleexample…` |
| `NX_BACKUP_S3_ACCESS_KEY` | Secret | Optional (bật cả bộ hoặc không bật) | db-backup | Access key của token **chỉ có quyền trên bucket sao lưu**, khác hoàn toàn token `NX_S3_*` của media (guard so sánh và từ chối nếu trùng) | `b1c2…` |
| `NX_BACKUP_S3_SECRET_KEY` | Secret | Optional (bật cả bộ hoặc không bật) | db-backup | Cùng bước tạo access key sao lưu; khác `NX_S3_SECRET_KEY` | chuỗi 64 hex |

### Variables

| Name | Secret or Variable | Required now / Reserved (feature) | Used by (workflow/service) | How to obtain/generate | Example format |
|:--|:--|:--|:--|:--|:--|
| `DEPLOY_PATH` | Variable | Required now | deploy.yml | Thư mục stack trên host | `/opt/nx` |
| `DEPLOY_SSH_KNOWN_HOSTS` | Variable | Required now | deploy.yml | Đúng một dòng `ssh-ed25519 <base64>` (khóa công khai của host, không có cột host); lấy và kiểm tra vân tay theo `host-hardening.md`. Thiếu hoặc sai thì deploy dừng trước khi mở kết nối | `ssh-ed25519 AAAAC3Nza…` |
| `NX_SIDECAR_PUBLIC_URL` | Variable | Optional (tính năng File) | host | URL công khai của sidecar qua tunnel | `https://files.example.com` |
| `NX_S3_ENDPOINT` | Variable | Optional (tính năng File) | sidecar, connector-zalo, connector-messenger | R2 → S3 API endpoint | `https://<account>.r2.cloudflarestorage.com` |
| `NX_S3_PUBLIC_ENDPOINT` | Variable | Optional (mặc định dùng `NX_S3_ENDPOINT`) | sidecar | Endpoint mà client dùng cho presigned URL (có thể trùng endpoint) | `https://<account>.r2.cloudflarestorage.com` |
| `NX_S3_BUCKET` | Variable | Optional (tính năng File) | sidecar, connector-zalo, connector-messenger | Tên bucket private | `nx-staging` |
| `NX_S3_REGION` | Variable | Optional (compose có mặc định) | sidecar, connector-zalo, connector-messenger | R2: `auto` | `auto` |
| `NX_S3_FORCE_PATH_STYLE` | Variable | Optional (mặc định `true`) | sidecar, connector-zalo, connector-messenger | `true` cho SeaweedFS (self-host), `false`/`true` cho R2 theo endpoint | `true` |
| `NX_POSTGRES_COPY_TIMEOUT` | Variable | Optional (mặc định `1800`) | remote-deploy.sh, `postgres-upgrade-init` | Giới hạn thời gian (giây) cho một lần sao chép database khi chuyển PostgreSQL 17 sang 18; chỉ cần đặt khi lần deploy báo chạy thử quá sát giới hạn (xem `postgres-18.md`) | `3600` |
| `NX_S3_SSE` | Variable | Optional | connector-zalo, connector-messenger | **Để trống với Cloudflare R2** (R2 tự mã hóa). `AES256` (SSE-S3, khóa do kho lưu trữ quản lý) chỉ cần khi bucket policy yêu cầu header mã hóa lúc ghi; AWS S3 mặc định đã tự mã hóa. Giá trị khác được connector gửi nguyên trong header `x-amz-server-side-encryption`, không kiểm tra; để trống thì không gửi header | (để trống) |
| `NX_ZALO_MEDIA_MAX_BYTES` | Variable | Optional | connector-zalo | Giới hạn kích thước ảnh, voice, file và avatar tải về (mặc định 25 MB = 26214400, tối đa 52428800); video luôn bị giới hạn 50 MB; chỉ áp dụng khi tải về, tệp gửi đi theo giới hạn của Zalo trong Nx (25 MB) | `26214400` |
| `NX_MESSENGER_MEDIA_MAX_BYTES` | Variable | Optional | connector-messenger | Giới hạn kích thước một attachment Messenger tải về (mặc định và tối đa 25 MB = 26214400) | `26214400` |
| `NX_MESSENGER_MEDIA_HOST_SUFFIXES` | Variable | Optional | connector-messenger | Hậu tố host CDN của Meta được phép tải attachment, phân tách bằng dấu phẩy (mặc định `fbcdn.net,fbsbx.com`) | `fbcdn.net,fbsbx.com` |
| `NX_MESSENGER_MEDIA_TIMEOUT_SECONDS` | Variable | Optional | connector-messenger | Thời gian tối đa cho một lần tải attachment, 1-60 giây (mặc định 30) | `30` |
| `NX_MESSENGER_MEDIA_CONCURRENCY` | Variable | Optional | connector-messenger | Số attachment tải song song trong cả tiến trình, 1-4 (mặc định 2) | `2` |
| `NX_ZALO_MEDIA_HOST_SUFFIXES` | Variable | Optional | connector-zalo | Danh sách hậu tố host CDN Zalo được phép tải media, phân tách bằng dấu phẩy (mặc định `zadn.vn,zdn.vn,zalo.me,zaloapp.com`) | `zadn.vn,zdn.vn,zalo.me,zaloapp.com` |
| `NX_ZALO_HISTORY_LOAD` | Variable | Optional | connector-zalo | Bật tải theo yêu cầu tin nhắn cũ hơn của hội thoại nhóm (chỉ nhóm). Bỏ trống là bật; `0` là tắt. Giá trị khác `1`, `true`, `0`, `false` làm connector dừng khi khởi động. Áp dụng cho mọi tài khoản Zalo của connector | `0` |
| `NX_ZALO_CONVERSATION_MARKER_SYNC` | Variable | Optional | connector-zalo | Bật đồng bộ ghim, tắt thông báo (mute) và đánh dấu chưa đọc (unread) của hội thoại sang Zalo. Bỏ trống là bật; `0` là tắt. Giá trị khác `1`, `true`, `0`, `false` làm connector dừng khi khởi động. Áp dụng cho mọi tài khoản Zalo của connector | `0` |
| `NX_ZALO_LOG_CONTENT_SHAPES` | Variable | Optional | connector-zalo | Ghi log loại tin, action và tên thuộc tính JSON của nội dung chưa phân loại và của bình chọn; không bao giờ ghi giá trị. Bỏ trống là tắt; chỉ `1` hoặc `true` mới bật. Dùng khi kiểm chứng một tính năng mới, xong thì tắt | `1` |
| `NX_CHANNEL_POLL_READ_ENABLED` | Variable | Optional | host | Cho nhân viên xem kết quả bình chọn của nhóm Zalo (chỉ đọc khi nhân viên bấm xem). Bỏ trống là bật; `0` là tắt (tắt luôn cả bỏ phiếu, kết thúc và tạo). Kiểm chứng tuỳ chọn: mục "Sau prompt 750" | `0` |
| `NX_CHANNEL_POLL_ACTIONS_ENABLED` | Variable | Optional | host | Cho nhân viên bỏ phiếu, kết thúc và tạo bình chọn trong nhóm Zalo. Bỏ trống là bật; `0` là tắt. Đặt `1` trong khi `NX_CHANNEL_POLL_READ_ENABLED` là `0` thì Host dừng khi khởi động. Kiểm chứng tuỳ chọn: mục "Sau prompt 751" | `0` |
| `NX_FRIEND_REQUEST_ENABLED` | Variable | Optional | host | Cho nhân viên tìm theo số điện thoại và gửi lời mời kết bạn Zalo (thủ công, từng người một; cần quyền `omnichannel.friend_request.send`). Bỏ trống là bật; `0` là tắt. Bốn mã lỗi của Zalo (216, 227, 1004, 1005) chưa được thấy trên tài khoản thật | `0` |
| `NX_FRIEND_REQUEST_DAILY_CAP` | Variable | Optional | host | Số lượt tìm và số lời mời mỗi tài khoản kênh trong 24 giờ, đếm riêng (từ 1 đến 100). Bỏ trống là 30 | `30` |
| `NX_CHANNEL_FRIEND_ANSWER_ENABLED` | Variable | Optional | host | Cho nhân viên chấp nhận hoặc từ chối lời mời kết bạn mà tài khoản Zalo nhận được, mỗi lần một lời mời. Bỏ trống là **bật**; `0` hoặc `false` là tắt; `1` hoặc `true` là bật; giá trị khác làm Host dừng khi khởi động. Việc hiển thị lời mời không có công tắc | `0` |
| `NX_SELF_HOST_STORAGE` | Variable | Optional | deploy/remote-deploy.sh | `true` để bật compose profile `self-host-storage` (SeaweedFS); bỏ trống với R2 | `true` |
| `NX_OMNICHANNEL_CONNECTORS` | Variable | Optional | deploy/remote-deploy.sh | Connector cần chạy, phân tách bằng dấu phẩy: `zalo`, `messenger`; mỗi connector cần cả khóa lẫn tên trong danh sách này; bỏ trống = không chạy connector nào; bỏ một connector khỏi danh sách (hoặc để trống) thì container của nó bị dừng và xóa ở lần deploy kế tiếp (dòng inbox/outbox trong PostgreSQL được giữ) | `messenger` |
| `NX_BOOTSTRAP_ORGANIZATION_SLUG` | Variable | Optional (cần cho lần deploy đầu tiên) | host | Slug tổ chức đầu tiên | `acme` |
| `NX_BOOTSTRAP_ORGANIZATION_NAME` | Variable | Optional (mặc định bằng slug) | host | Tên hiển thị tổ chức; chỉ dùng khi tạo tổ chức, sau đó đổi trong trang quản trị | `Acme Corp` |
| `NX_BOOTSTRAP_OWNER_EMAIL` | Variable | Optional (cần cho lần deploy đầu tiên) | host | Email chủ sở hữu tổ chức | `owner@example.com` |
| `NX_BOOTSTRAP_OWNER_NAME` | Variable | Optional (mặc định `Owner`) | host | Tên hiển thị chủ sở hữu | `Nguyen Van A` |
| `CLOUDFLARED_VERSION` | Variable | Optional (mặc định `2025.11.1`) | service `cloudflared` | Tag image `cloudflare/cloudflared` | `2025.11.1` |
| `NX_ENVIRONMENT` | Variable | Optional (mặc định `Production`) | host, sidecar, connector-* | Tên môi trường runtime | `Production` |
| `NX_WS_PORT` | Variable | Optional (mặc định `57300`) | host | Cổng WebSocket trong container (tunnel trỏ tới đây) | `57300` |
| `NX_WS_ALLOWED_ORIGINS` | Variable | Optional (mặc định rỗng = không kiểm tra origin) | host, object-storage (self-host) | Danh sách origin trình duyệt được phép mở WebSocket, phân tách bằng dấu phẩy; origin chính xác của cổng quản trị. Self-host: kho SeaweedFS cũng chỉ trả lời CORS cho các origin này (cổng chuyển logo, tệp của hồ sơ nhân viên và tải ảnh đại diện trực tiếp với kho) | `https://admin.example.com` |
| `NX_MAX_CONNECTIONS` | Variable | Optional (mặc định `4096`) | host | Số kết nối WebSocket đồng thời tối đa của `Nx.Host`; bỏ trống = mặc định | `4096` |
| `NX_TRUSTED_PROXIES` | Variable | Optional (mặc định compose `172.30.77.250/32`) | host | Danh sách IP/CIDR của reverse proxy được phép khai báo IP client (`CF-Connecting-IP`), phân tách bằng dấu phẩy; mặc định compose = địa chỉ cố định của `cloudflared`; giá trị rỗng giữ mặc định này; đặt khi dùng topology proxy khác; prefix tối thiểu `/8` (IPv4) và `/16` (IPv6) | `172.30.77.250/32` |
| `NX_CLIENT_IP_HEADER` | Variable | Optional (mặc định `CfConnectingIp`) | host | Header chứa IP client: `CfConnectingIp`, `XRealIp`, `XForwardedFor` hoặc `Auto` | `CfConnectingIp` |
| `NX_MAX_CONNECTIONS_PER_IP` | Variable | Optional (mặc định `600`) | host | Số kết nối đồng thời tối đa từ một địa chỉ client (văn phòng sau một NAT được tính là một địa chỉ); trần subnet /24 gấp đôi; khoảng 1-10000 | `600` |
| `NX_CONNECT_ATTEMPTS_PER_IP_WINDOW` | Variable | Optional (mặc định `1500`) | host | Số lần thử kết nối tối đa từ một địa chỉ client trong mỗi cửa sổ 5 giây (văn phòng sau một NAT được tính là một địa chỉ); khoảng 1-1000000 | `1500` |
| `NX_RATE_LIMIT_CAPACITY` | Variable | Optional (mặc định `64`) | host | Dung lượng bucket token toàn cục cho gói tin khung (handshake, keepalive) tính theo từng kết nối và từng opcode; khoảng 1-1000000; giá trị cũ `1500` không còn cần thiết và có thể bỏ trống | `64` |
| `NX_RATE_LIMIT_REFILL_PER_SECOND` | Variable | Optional (mặc định `32`) | host | Số token nạp lại mỗi giây cho bucket toàn cục, tính theo từng kết nối và từng opcode; khoảng 1-100000; giá trị cũ `200` không còn cần thiết và có thể bỏ trống | `32` |
| `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER` | Variable | Optional (mặc định `100`) | host | Hệ số bucket tổng hợp mềm theo địa chỉ client: giới hạn mỗi opcode/policy nhân hệ số này chặn cả một địa chỉ (chỉ làm chậm, không khóa); khoảng 0-10000, 0 tắt. `MaxTrackedEndpoints` được suy ra từ `NX_MAX_CONNECTIONS` (x 256, từ 100000 đến 4000000) và không có khóa cấu hình | `100` |
| `NX_RESUME_MAX_CONCURRENT` | Variable | Optional (mặc định tự suy ra) | host | Số tác vụ AuthenticateSession (khôi phục phiên) chạy đồng thời tối đa trên mỗi node; bỏ trống = tự suy ra từ `NX_MAX_CONNECTIONS`, `Maximum Pool Size` của Npgsql và số CPU; khoảng 1-256 (trần tự suy ra là 64) | |
| `NX_STORAGE_CEILING_GB` | Variable | Optional (mặc định tắt) | host | Trần dung lượng lưu trữ cho mỗi tổ chức, tính bằng GB nguyên (1 GB = 1024³ byte); bỏ trống hoặc `0` = không có trần. Quản trị tổ chức chỉ đặt được giới hạn thấp hơn hoặc bằng trần. Khi đầy, tệp mới do thành viên tải lên bị từ chối; tệp của khách, bản xuất dữ liệu, ảnh đại diện và tệp đã lưu không bị ảnh hưởng | `500` |
| `NX_STORAGE_ENCRYPTED_AT_REST` | Variable | Optional (cần để tải tệp vào hồ sơ nhân viên) | host | Người vận hành khai rằng kho object mã hóa dữ liệu nó lưu: `true` hoặc `1` là có; bỏ trống hay giá trị khác là không, và khi đó không tải được tệp mới vào hồ sơ nhân viên (tệp đã có vẫn xem, tải, sửa, xóa được). Giá trị khác `true`, `1`, `false`, `0` bị cảnh báo một lần trong log. Đặt `true` với Cloudflare R2; **bỏ trống** với kho self-host của repository này (ghi không mã hóa). Nx không kiểm tra lời khai, và đổi giá trị không làm gì với tệp đã lưu | `true` |
| `NX_SERVER_COUNTRY` | Variable | Optional (mặc định deploy tự tra) | deploy.yml, host | Mã quốc gia 2 chữ cái (ISO 3166-1) nơi lưu lượng của server đi ra. Xem mục "Quốc gia của server" | `VN` |
| `FCM_PROJECT_ID` | Variable | Optional (push FCM) | Nx.FCM | Firebase console → Project settings | `nx-push-prod` |
| `APNS_KEY_ID` | Variable | Optional (push APNs) | Nx.FCM | Apple Developer → Keys | `ABC123DEFG` |
| `APNS_TEAM_ID` | Variable | Optional (push APNs) | Nx.FCM | Apple Developer → Membership | `TEAM123456` |
| `APNS_BUNDLE_ID` | Variable | Optional (push APNs) | Nx.FCM | Bundle id của app iOS (hoặc macOS — dùng làm `apns-topic`; xem `push-providers.md`) | `com.example.nx` |
| `APNS_USE_SANDBOX` | Variable | Optional (mặc định `false`) | Nx.FCM | `true` cho staging | `false` |
| `WNS_CLIENT_ID` | Variable | Optional (push WNS) | Nx.FCM | Microsoft Partner Center → app → WNS | `ms-app://…` |
| `ADMIN_PAGES_PROJECT` | Variable | Required for admin portal | deploy-admin.yml | Tên project Cloudflare Pages (Direct Upload) của environment | `nx-admin-staging` |
| `ADMIN_WEBSOCKET_URL` | Variable | Optional (khuyến nghị cho production) | deploy-admin.yml | URL `wss://` công khai của `Nx.Host` qua tunnel; để trống thì portal mở màn hình chọn server; nếu đặt, phải là `wss://` hợp lệ (được kiểm tra nghiêm ngặt khi build) | `wss://nx-staging.example.com/ws/` |
| `ADMIN_SERVER_PUBLIC_KEY` | Variable | Optional (khuyến nghị cho production) | deploy-admin.yml | Khóa công khai X25519 của `Nx.Host` (log khi khởi động); khác nhau theo environment; để trống thì trình duyệt yêu cầu xác nhận khóa của server; nếu đặt, phải là 64 ký tự hex (kiểm tra nghiêm ngặt khi build) | `0123456789abcdef…` (64 hex, ví dụ giả) |
| `ADMIN_ORGANIZATION_SLUG` | Variable | Optional | deploy-admin.yml | Slug tổ chức điền sẵn ở form đăng nhập; bỏ trống thì form hỏi | `acme` |
| `ADMIN_STORAGE_ORIGIN` | Variable | Optional (bỏ trống thì cổng không chuyển tệp) | deploy-admin.yml | Địa chỉ lưu trữ duy nhất mà cổng được gửi và nhận logo cùng tệp của hồ sơ nhân viên, và tải về ảnh đại diện: origin của link đã ký, dạng `https://host[:port]` (xem `admin-portal.md`) | `https://files-staging.example.com` |
| `ADMIN_LEGAL_OPERATOR_NAME` | Variable | Optional (cảnh báo khi trống; cần cho Meta) | deploy-admin.yml | Tên pháp lý của bên vận hành, hiển thị trên /privacy/ và /data-deletion/ (1-200 ký tự) | `Công ty TNHH Ví dụ` |
| `ADMIN_LEGAL_OPERATOR_ADDRESS` | Variable | Optional (cảnh báo khi trống; cần cho Meta) | deploy-admin.yml | Địa chỉ liên hệ bưu chính của bên vận hành (1-300 ký tự) | `1 Đường A, Quận B, TP. C` |
| `ADMIN_LEGAL_CONTACT_EMAIL` | Variable | Optional (cảnh báo khi trống; cần cho Meta) | deploy-admin.yml | E-mail tiếp nhận yêu cầu về dữ liệu cá nhân (đúng định dạng e-mail); Meta yêu cầu có liên hệ | `privacy@example.com` |
| `ADMIN_LEGAL_EFFECTIVE_DATE` | Variable | Optional (cảnh báo khi trống; cần cho Meta) | deploy-admin.yml | Ngày hiệu lực `YYYY-MM-DD`; bỏ trống thì dùng ngày UTC của lần deploy | `2026-12-21` |
| `ADMIN_LEGAL_BACKUP_RETENTION` | Variable | Optional (cảnh báo khi trống; cần cho Meta) | deploy-admin.yml | Thời hạn bản sao lưu còn giữ dữ liệu đã xoá (1-120 ký tự, theo `restore.md`) | `about 35 days` |
| `NX_BACKUP_S3_ENDPOINT` | Variable | Optional (bật cả bộ hoặc không bật) | db-backup | Endpoint S3 off-site, **chỉ `https://`** (ví dụ R2 của một tài khoản/bucket riêng); không được là `object-storage` trong stack | `https://<account>.r2.cloudflarestorage.com` |
| `NX_BACKUP_S3_BUCKET` | Variable | Optional (bật cả bộ hoặc không bật) | db-backup | Bucket riêng cho sao lưu, **khác `NX_S3_BUCKET`** (guard từ chối nếu trùng); không public | `nx-backup-prod` |
| `NX_BACKUP_S3_REGION` | Variable | Optional (bật cả bộ hoặc không bật) | db-backup | Region S3 (mặc định `auto`, đúng cho R2) | `auto` |
| `NX_BACKUP_S3_PREFIX` | Variable | Optional (bật cả bộ hoặc không bật) | db-backup | Tiền tố object trong bucket, kết thúc bằng `/` (mặc định `nx/`) | `nx/` |
| `NX_BACKUP_AT_UTC` | Variable | Optional (bật cả bộ hoặc không bật) | db-backup | Giờ UTC chạy sao lưu hằng ngày, dạng `HH:MM` (mặc định `19:00` = 02:00 giờ Việt Nam) | `19:00` |
| `NX_BACKUP_KEEP_DAILY` | Variable | Optional (bật cả bộ hoặc không bật) | db-backup | Số ngày giữ bản sao lưu hằng ngày (mặc định 7, tối thiểu 1) | `7` |
| `NX_BACKUP_KEEP_WEEKLY` | Variable | Optional (bật cả bộ hoặc không bật) | db-backup | Số bản hằng tuần giữ thêm (mặc định 4) | `4` |
| `NX_BACKUP_KEEP_MONTHLY` | Variable | Optional (bật cả bộ hoặc không bật) | db-backup | Số bản hằng tháng giữ thêm (mặc định **0** để nằm trong cửa sổ 35 ngày của PDP; đặt lớn hơn là quyết định có chủ đích của vận hành, xem `restore.md`) | `0` |
| `NX_BACKUP_KEEP_PREDEPLOY` | Variable | Optional (bật cả bộ hoặc không bật) | db-backup | Số bản sao lưu trước deploy giữ lại (mặc định 3, tối thiểu 1) | `3` |

## Environment `production`

Cấu hình riêng cho từng environment (staging và production dùng tunnel, database, bucket và khóa khác nhau).

### Secrets

| Name | Secret or Variable | Required now / Reserved (feature) | Used by (workflow/service) | How to obtain/generate | Example format |
|:--|:--|:--|:--|:--|:--|
| `DEPLOY_HOST` | Secret | Required now | deploy.yml | Hostname hoặc IP của host deploy (SSH trực tiếp); khác nhau theo environment | `deploy-staging.example.com` |
| `DEPLOY_PORT` | Secret | Optional (mặc định `22`) | deploy.yml | Cổng SSH nếu đổi khỏi 22 (xem `host-hardening.md`); khi khác 22, dòng `known_hosts` dùng dạng `[host]:port` | `22` |
| `DEPLOY_USER` | Secret | Required now | deploy.yml | User deploy trên host (thuộc nhóm `docker`, không có sudo) | `deploy` |
| `DEPLOY_SSH_KEY` | Secret | Required now | deploy.yml | `ssh-keygen -t ed25519 -f nx-deploy-<env> -C nx-deploy-<env>`; **một khóa riêng cho mỗi environment**; public key vào `authorized_keys` của user deploy | `-----BEGIN OPENSSH PRIVATE KEY-----…` |
| `CLOUDFLARE_TUNNEL_TOKEN` | Secret | Optional (truy cập từ bên ngoài) | service `cloudflared` | Zero Trust → Networks → Tunnels → tunnel của environment → Install connector | `eyJhIjoi…` |
| `GHCR_PULL_TOKEN` | Secret | Optional | deploy.yml (docker login trên host) | Mặc định deploy dùng `GITHUB_TOKEN` ngắn hạn (`packages: read`). Chỉ đặt PAT classic `read:packages` nếu GHCR trả `denied`: trước hết cấp quyền Read cho repository ở mỗi package (Package settings → Manage Actions access), nếu vẫn không được thì dùng PAT | `ghp_…` |
| `POSTGRES_PASSWORD` | Secret | Required now | postgres, postgres-roles-init, migrate-init | `openssl rand -base64 32 | tr -d '/+=\n'` | 32+ ký tự |
| `NX_DB_RUNTIME_PASSWORD` | Secret | Required now | host, sidecar, connector-zalo, connector-messenger, fcm, postgres-roles-init | `openssl rand -base64 32 | tr -d '/+=\n'` | 32+ ký tự |
| `NX_STORAGE_TICKET_SECRET` | Secret | Optional (tính năng File) | host, sidecar | `openssl rand -base64 48` | base64 ≥ 32 byte |
| `NX_S3_ACCESS_KEY` | Secret | Optional (tính năng File) | sidecar, connector-zalo, connector-messenger | R2 → Manage API tokens (S3 compatible) | `a1b2…` |
| `NX_S3_SECRET_KEY` | Secret | Optional (tính năng File) | sidecar, connector-zalo, connector-messenger | Cùng bước tạo access key | chuỗi 64 hex |
| `NX_BOOTSTRAP_OWNER_PASSWORD` | Secret | Optional (cần cho lần deploy đầu tiên) | host (bootstrap tổ chức đầu tiên) | Tự đặt, mạnh; đổi sau lần đăng nhập đầu | 16+ ký tự |
| `NX_OMNI_SECRET_KEY` | Secret | Optional (cần cho connector `zalo`) | connector-zalo | `openssl rand -base64 32` (32 byte ngẫu nhiên) | base64 44 ký tự |
| `FACEBOOK_APP_SECRET` | Secret | Optional (omnichannel) | sidecar | Meta for Developers → App settings → Basic | hex 32 ký tự |
| `FACEBOOK_APP_SECRET_PREVIOUS` | Secret | Optional (omnichannel) | sidecar | Bí mật cũ giữ trong lúc xoay vòng; xóa sau khi Meta đã chuyển sang bí mật mới | hex 32 ký tự |
| `FACEBOOK_VERIFY_TOKEN` | Secret | Optional (omnichannel) | sidecar (webhook verify) | Tự đặt chuỗi ngẫu nhiên, nhập cùng giá trị trong cấu hình webhook Meta | `openssl rand -hex 16` |
| `NX_PAGE_TOKEN_KEY` | Secret | Optional (cần cho connector `messenger`) | host, connector-messenger | `openssl rand -base64 32` (32 byte ngẫu nhiên); khác `NX_OMNI_SECRET_KEY`; đổi khóa thì token Page đã lưu không đọc được, phải kết nối lại từng Page | base64 44 ký tự |
| `NX_CHANNEL_PROXY_KEY` | Secret | Optional (proxy có user và mật khẩu) | host, connector-zalo | `openssl rand -base64 32` (32 byte ngẫu nhiên); khác `NX_OMNI_SECRET_KEY` và `NX_PAGE_TOKEN_KEY`; đổi hoặc mất khóa thì phải nhập lại mật khẩu từng proxy | base64 44 ký tự |
| `NX_STAFF_RECORD_KEY` | Secret | Optional (cần để nhập và xem số CCCD/hộ chiếu, mã số thuế, số tài khoản, lương trong hồ sơ nhân viên) | host | `openssl rand -base64 32` (32 byte ngẫu nhiên); khác mọi khóa khác; mất hoặc đổi khóa thì các giá trị đã lưu không đọc được (xem `restore.md`) | base64 44 ký tự |
| `FCM_SERVICE_ACCOUNT_JSON_B64` | Secret | Optional (push FCM) | Nx.FCM | Xem `push-providers.md` | base64 một dòng |
| `APNS_AUTH_KEY_P8_B64` | Secret | Optional (push APNs) | Nx.FCM | Xem `push-providers.md` | base64 một dòng |
| `WNS_CLIENT_SECRET` | Secret | Optional (push WNS) | Nx.FCM | Xem `push-providers.md` | chuỗi do Microsoft cấp |
| `CLOUDFLARE_API_TOKEN` | Secret | Required for admin portal | deploy-admin.yml | Cloudflare → My Profile → API Tokens → chỉ quyền `Account · Cloudflare Pages · Edit` (xem `admin-portal.md`) | `xxxxxxxx…` (40 ký tự) |
| `CLOUDFLARE_ACCOUNT_ID` | Secret | Required for admin portal | deploy-admin.yml | Cloudflare dashboard → Workers & Pages → Account ID | chuỗi hex 32 ký tự |
| `NX_BACKUP_AGE_RECIPIENT` | Secret | Optional (khuyến nghị mạnh trên production) | db-backup, deploy/backup/check-config.sh | Chạy `age-keygen -o nx-backup.key` trên máy offline của chủ sở hữu; chỉ dán dòng `age1…` (public key, 1–3 giá trị cách nhau bằng dấu phẩy) vào đây. **Khóa riêng `AGE-SECRET-KEY-…` không bao giờ được đưa lên GitHub hay server** (guard từ chối). Là Secret có chủ đích để không ai dán nhầm khóa riêng vào Variable hiển thị công khai | `age1exampleexampleexample…` |
| `NX_BACKUP_S3_ACCESS_KEY` | Secret | Optional (khuyến nghị mạnh trên production) | db-backup | Access key của token **chỉ có quyền trên bucket sao lưu**, khác hoàn toàn token `NX_S3_*` của media (guard so sánh và từ chối nếu trùng) | `b1c2…` |
| `NX_BACKUP_S3_SECRET_KEY` | Secret | Optional (khuyến nghị mạnh trên production) | db-backup | Cùng bước tạo access key sao lưu; khác `NX_S3_SECRET_KEY` | chuỗi 64 hex |

> `NX_PAGE_TOKEN_KEY` được tạo một lần cho mỗi GitHub Environment (staging và production dùng khóa khác nhau) và phải được sao lưu cùng các secret khác; mất khóa thì token Page đã lưu không đọc được và phải kết nối lại từng Page.

### Quốc gia của server

Trang quản trị khuyên dùng proxy trước khi đăng nhập một tài khoản Zalo từ server đặt ngoài Việt Nam. Nó chỉ cảnh báo và hỏi xác nhận, không chặn. Server biết mình ở đâu qua `NX_SERVER_COUNTRY`; không tiến trình nào của Nx tự tra cứu.

- Bỏ trống biến này thì `deploy.yml` tự tra: phân giải `DEPLOY_HOST` rồi hỏi dịch vụ đăng ký công khai `https://rdap.org` về địa chỉ công khai đó. **Mỗi lần deploy mà không đặt biến đều gửi địa chỉ của server tới dịch vụ này** (chỉ địa chỉ, không gửi tên máy hay dữ liệu nào khác).
- Kết quả là nước đăng ký của địa chỉ, thường nhưng không phải luôn là nước đặt máy. Không tra được thì deploy vẫn chạy, có một cảnh báo, và trang quản trị không hiện gì.
- Đặt biến bằng tay khi: server đi ra Internet qua một địa chỉ khác với `DEPLOY_HOST`; server được cài không qua workflow này (ghi vào file `.env` trên host); hoặc kết quả tra cứu sai. Đã đặt thì không tra cứu gì nữa.
- Giá trị không phải hai chữ cái được coi là không biết.

### Proxy riêng cho từng tài khoản kênh

Quản trị tổ chức có thể gán cho một tài khoản kênh (hiện chỉ Zalo cá nhân) một proxy HTTP hoặc SOCKS5. Việc đăng nhập QR và bộ lắng nghe của tài khoản đó chỉ đi qua proxy; proxy hỏng, thiếu, không đọc được hoặc phân giải ra địa chỉ nội bộ thì tài khoản chuyển sang trạng thái `proxy_unavailable` và **không bao giờ kết nối thẳng**. Địa chỉ proxy phải là địa chỉ công khai: proxy trong mạng riêng chưa được hỗ trợ.

- Một lần tra DNS thất bại hoặc quá hạn khi đang chạy thì vẫn dùng địa chỉ đã kiểm tra gần nhất; hai lần liên tiếp, hoặc một địa chỉ nội bộ, thì dừng kết nối.
- Tin nhắn gửi đi khi proxy không mở được đường tới Zalo (chưa gửi gì) được thử lại theo lịch thường; khi đường đã mở mà lỗi thì không gửi lại (`send_outcome_unknown`).

- **Tải media (ảnh, video, tệp) vẫn đi thẳng từ server**, không qua proxy.
- `NX_CHANNEL_PROXY_KEY` mã hóa user và mật khẩu proxy. Không có khóa, proxy không cần mật khẩu vẫn dùng được, còn việc lưu proxy có mật khẩu bị từ chối. Khóa thiếu hoặc sai định dạng chỉ ghi log, tiến trình vẫn khởi động.
- `NX_STAFF_RECORD_KEY` mã hóa bốn giá trị được bảo vệ của hồ sơ nhân viên. Chỉ `host` giữ khóa này. Không có khóa, hồ sơ vẫn dùng được nhưng không nhập và không xem được bốn giá trị đó. Khóa sai định dạng hoặc trùng khóa khác chỉ ghi log, tiến trình vẫn khởi động.
- Sao lưu khóa cùng các secret khác. Mất hoặc đổi khóa thì phải nhập lại mật khẩu của từng proxy.

### Variables

| Name | Secret or Variable | Required now / Reserved (feature) | Used by (workflow/service) | How to obtain/generate | Example format |
|:--|:--|:--|:--|:--|:--|
| `DEPLOY_PATH` | Variable | Required now | deploy.yml | Thư mục stack trên host | `/opt/nx` |
| `DEPLOY_SSH_KNOWN_HOSTS` | Variable | Required now | deploy.yml | Đúng một dòng `ssh-ed25519 <base64>` (khóa công khai của host, không có cột host); lấy và kiểm tra vân tay theo `host-hardening.md`. Thiếu hoặc sai thì deploy dừng trước khi mở kết nối | `ssh-ed25519 AAAAC3Nza…` |
| `NX_SIDECAR_PUBLIC_URL` | Variable | Optional (tính năng File) | host | URL công khai của sidecar qua tunnel | `https://files.example.com` |
| `NX_S3_ENDPOINT` | Variable | Optional (tính năng File) | sidecar, connector-zalo, connector-messenger | R2 → S3 API endpoint | `https://<account>.r2.cloudflarestorage.com` |
| `NX_S3_PUBLIC_ENDPOINT` | Variable | Optional (mặc định dùng `NX_S3_ENDPOINT`) | sidecar | Endpoint mà client dùng cho presigned URL (có thể trùng endpoint) | `https://<account>.r2.cloudflarestorage.com` |
| `NX_S3_BUCKET` | Variable | Optional (tính năng File) | sidecar, connector-zalo, connector-messenger | Tên bucket private | `nx-staging` |
| `NX_S3_REGION` | Variable | Optional (compose có mặc định) | sidecar, connector-zalo, connector-messenger | R2: `auto` | `auto` |
| `NX_S3_FORCE_PATH_STYLE` | Variable | Optional (mặc định `true`) | sidecar, connector-zalo, connector-messenger | `true` cho SeaweedFS (self-host), `false`/`true` cho R2 theo endpoint | `true` |
| `NX_S3_SSE` | Variable | Optional | connector-zalo, connector-messenger | **Để trống với Cloudflare R2** (R2 tự mã hóa). `AES256` (SSE-S3, khóa do kho lưu trữ quản lý) chỉ cần khi bucket policy yêu cầu header mã hóa lúc ghi; AWS S3 mặc định đã tự mã hóa. Giá trị khác được connector gửi nguyên trong header `x-amz-server-side-encryption`, không kiểm tra; để trống thì không gửi header | (để trống) |
| `NX_ZALO_MEDIA_MAX_BYTES` | Variable | Optional | connector-zalo | Giới hạn kích thước ảnh, voice, file và avatar tải về (mặc định 25 MB = 26214400, tối đa 52428800); video luôn bị giới hạn 50 MB; chỉ áp dụng khi tải về, tệp gửi đi theo giới hạn của Zalo trong Nx (25 MB) | `26214400` |
| `NX_MESSENGER_MEDIA_MAX_BYTES` | Variable | Optional | connector-messenger | Giới hạn kích thước một attachment Messenger tải về (mặc định và tối đa 25 MB = 26214400) | `26214400` |
| `NX_MESSENGER_MEDIA_HOST_SUFFIXES` | Variable | Optional | connector-messenger | Hậu tố host CDN của Meta được phép tải attachment, phân tách bằng dấu phẩy (mặc định `fbcdn.net,fbsbx.com`) | `fbcdn.net,fbsbx.com` |
| `NX_MESSENGER_MEDIA_TIMEOUT_SECONDS` | Variable | Optional | connector-messenger | Thời gian tối đa cho một lần tải attachment, 1-60 giây (mặc định 30) | `30` |
| `NX_MESSENGER_MEDIA_CONCURRENCY` | Variable | Optional | connector-messenger | Số attachment tải song song trong cả tiến trình, 1-4 (mặc định 2) | `2` |
| `NX_ZALO_MEDIA_HOST_SUFFIXES` | Variable | Optional | connector-zalo | Danh sách hậu tố host CDN Zalo được phép tải media, phân tách bằng dấu phẩy (mặc định `zadn.vn,zdn.vn,zalo.me,zaloapp.com`) | `zadn.vn,zdn.vn,zalo.me,zaloapp.com` |
| `NX_ZALO_HISTORY_LOAD` | Variable | Optional | connector-zalo | Bật tải theo yêu cầu tin nhắn cũ hơn của hội thoại nhóm (chỉ nhóm). Bỏ trống là bật; `0` là tắt. Giá trị khác `1`, `true`, `0`, `false` làm connector dừng khi khởi động. Áp dụng cho mọi tài khoản Zalo của connector | `0` |
| `NX_ZALO_CONVERSATION_MARKER_SYNC` | Variable | Optional | connector-zalo | Bật đồng bộ ghim, tắt thông báo (mute) và đánh dấu chưa đọc (unread) của hội thoại sang Zalo. Bỏ trống là bật; `0` là tắt. Giá trị khác `1`, `true`, `0`, `false` làm connector dừng khi khởi động. Áp dụng cho mọi tài khoản Zalo của connector | `0` |
| `NX_ZALO_LOG_CONTENT_SHAPES` | Variable | Optional | connector-zalo | Ghi log loại tin, action và tên thuộc tính JSON của nội dung chưa phân loại và của bình chọn; không bao giờ ghi giá trị. Bỏ trống là tắt; chỉ `1` hoặc `true` mới bật. Dùng khi kiểm chứng một tính năng mới, xong thì tắt | `1` |
| `NX_CHANNEL_POLL_READ_ENABLED` | Variable | Optional | host | Cho nhân viên xem kết quả bình chọn của nhóm Zalo (chỉ đọc khi nhân viên bấm xem). Bỏ trống là bật; `0` là tắt (tắt luôn cả bỏ phiếu, kết thúc và tạo). Kiểm chứng tuỳ chọn: mục "Sau prompt 750" | `0` |
| `NX_CHANNEL_POLL_ACTIONS_ENABLED` | Variable | Optional | host | Cho nhân viên bỏ phiếu, kết thúc và tạo bình chọn trong nhóm Zalo. Bỏ trống là bật; `0` là tắt. Đặt `1` trong khi `NX_CHANNEL_POLL_READ_ENABLED` là `0` thì Host dừng khi khởi động. Kiểm chứng tuỳ chọn: mục "Sau prompt 751" | `0` |
| `NX_FRIEND_REQUEST_ENABLED` | Variable | Optional | host | Cho nhân viên tìm theo số điện thoại và gửi lời mời kết bạn Zalo (thủ công, từng người một; cần quyền `omnichannel.friend_request.send`). Bỏ trống là bật; `0` là tắt. Bốn mã lỗi của Zalo (216, 227, 1004, 1005) chưa được thấy trên tài khoản thật | `0` |
| `NX_FRIEND_REQUEST_DAILY_CAP` | Variable | Optional | host | Số lượt tìm và số lời mời mỗi tài khoản kênh trong 24 giờ, đếm riêng (từ 1 đến 100). Bỏ trống là 30 | `30` |
| `NX_CHANNEL_FRIEND_ANSWER_ENABLED` | Variable | Optional | host | Cho nhân viên chấp nhận hoặc từ chối lời mời kết bạn mà tài khoản Zalo nhận được, mỗi lần một lời mời. Bỏ trống là **bật**; `0` hoặc `false` là tắt; `1` hoặc `true` là bật; giá trị khác làm Host dừng khi khởi động. Việc hiển thị lời mời không có công tắc | `0` |
| `NX_SELF_HOST_STORAGE` | Variable | Optional | deploy/remote-deploy.sh | `true` để bật compose profile `self-host-storage` (SeaweedFS); bỏ trống với R2 | `true` |
| `NX_OMNICHANNEL_CONNECTORS` | Variable | Optional | deploy/remote-deploy.sh | Connector cần chạy, phân tách bằng dấu phẩy: `zalo`, `messenger`; mỗi connector cần cả khóa lẫn tên trong danh sách này; bỏ trống = không chạy connector nào; bỏ một connector khỏi danh sách (hoặc để trống) thì container của nó bị dừng và xóa ở lần deploy kế tiếp (dòng inbox/outbox trong PostgreSQL được giữ) | `messenger` |
| `NX_BOOTSTRAP_ORGANIZATION_SLUG` | Variable | Optional (cần cho lần deploy đầu tiên) | host | Slug tổ chức đầu tiên | `acme` |
| `NX_BOOTSTRAP_ORGANIZATION_NAME` | Variable | Optional (mặc định bằng slug) | host | Tên hiển thị tổ chức; chỉ dùng khi tạo tổ chức, sau đó đổi trong trang quản trị | `Acme Corp` |
| `NX_BOOTSTRAP_OWNER_EMAIL` | Variable | Optional (cần cho lần deploy đầu tiên) | host | Email chủ sở hữu tổ chức | `owner@example.com` |
| `NX_BOOTSTRAP_OWNER_NAME` | Variable | Optional (mặc định `Owner`) | host | Tên hiển thị chủ sở hữu | `Nguyen Van A` |
| `CLOUDFLARED_VERSION` | Variable | Optional (mặc định `2025.11.1`) | service `cloudflared` | Tag image `cloudflare/cloudflared` | `2025.11.1` |
| `NX_ENVIRONMENT` | Variable | Optional (mặc định `Production`) | host, sidecar, connector-* | Tên môi trường runtime | `Production` |
| `NX_WS_PORT` | Variable | Optional (mặc định `57300`) | host | Cổng WebSocket trong container (tunnel trỏ tới đây) | `57300` |
| `NX_WS_ALLOWED_ORIGINS` | Variable | Optional (mặc định rỗng = không kiểm tra origin) | host, object-storage (self-host) | Danh sách origin trình duyệt được phép mở WebSocket, phân tách bằng dấu phẩy; origin chính xác của cổng quản trị. Self-host: kho SeaweedFS cũng chỉ trả lời CORS cho các origin này (cổng chuyển logo, tệp của hồ sơ nhân viên và tải ảnh đại diện trực tiếp với kho) | `https://admin.example.com` |
| `NX_MAX_CONNECTIONS` | Variable | Optional (mặc định `4096`) | host | Số kết nối WebSocket đồng thời tối đa của `Nx.Host`; bỏ trống = mặc định | `4096` |
| `NX_TRUSTED_PROXIES` | Variable | Optional (mặc định compose `172.30.77.250/32`) | host | Danh sách IP/CIDR của reverse proxy được phép khai báo IP client (`CF-Connecting-IP`), phân tách bằng dấu phẩy; mặc định compose = địa chỉ cố định của `cloudflared`; giá trị rỗng giữ mặc định này; đặt khi dùng topology proxy khác; prefix tối thiểu `/8` (IPv4) và `/16` (IPv6) | `172.30.77.250/32` |
| `NX_CLIENT_IP_HEADER` | Variable | Optional (mặc định `CfConnectingIp`) | host | Header chứa IP client: `CfConnectingIp`, `XRealIp`, `XForwardedFor` hoặc `Auto` | `CfConnectingIp` |
| `NX_MAX_CONNECTIONS_PER_IP` | Variable | Optional (mặc định `600`) | host | Số kết nối đồng thời tối đa từ một địa chỉ client (văn phòng sau một NAT được tính là một địa chỉ); trần subnet /24 gấp đôi; khoảng 1-10000 | `600` |
| `NX_CONNECT_ATTEMPTS_PER_IP_WINDOW` | Variable | Optional (mặc định `1500`) | host | Số lần thử kết nối tối đa từ một địa chỉ client trong mỗi cửa sổ 5 giây (văn phòng sau một NAT được tính là một địa chỉ); khoảng 1-1000000 | `1500` |
| `NX_RATE_LIMIT_CAPACITY` | Variable | Optional (mặc định `64`) | host | Dung lượng bucket token toàn cục cho gói tin khung (handshake, keepalive) tính theo từng kết nối và từng opcode; khoảng 1-1000000; giá trị cũ `1500` không còn cần thiết và có thể bỏ trống | `64` |
| `NX_RATE_LIMIT_REFILL_PER_SECOND` | Variable | Optional (mặc định `32`) | host | Số token nạp lại mỗi giây cho bucket toàn cục, tính theo từng kết nối và từng opcode; khoảng 1-100000; giá trị cũ `200` không còn cần thiết và có thể bỏ trống | `32` |
| `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER` | Variable | Optional (mặc định `100`) | host | Hệ số bucket tổng hợp mềm theo địa chỉ client: giới hạn mỗi opcode/policy nhân hệ số này chặn cả một địa chỉ (chỉ làm chậm, không khóa); khoảng 0-10000, 0 tắt. `MaxTrackedEndpoints` được suy ra từ `NX_MAX_CONNECTIONS` (x 256, từ 100000 đến 4000000) và không có khóa cấu hình | `100` |
| `NX_RESUME_MAX_CONCURRENT` | Variable | Optional (mặc định tự suy ra) | host | Số tác vụ AuthenticateSession (khôi phục phiên) chạy đồng thời tối đa trên mỗi node; bỏ trống = tự suy ra từ `NX_MAX_CONNECTIONS`, `Maximum Pool Size` của Npgsql và số CPU; khoảng 1-256 (trần tự suy ra là 64) | |
| `NX_STORAGE_CEILING_GB` | Variable | Optional (mặc định tắt) | host | Trần dung lượng lưu trữ cho mỗi tổ chức, tính bằng GB nguyên (1 GB = 1024³ byte); bỏ trống hoặc `0` = không có trần. Quản trị tổ chức chỉ đặt được giới hạn thấp hơn hoặc bằng trần. Khi đầy, tệp mới do thành viên tải lên bị từ chối; tệp của khách, bản xuất dữ liệu, ảnh đại diện và tệp đã lưu không bị ảnh hưởng | `500` |
| `NX_STORAGE_ENCRYPTED_AT_REST` | Variable | Optional (cần để tải tệp vào hồ sơ nhân viên) | host | Người vận hành khai rằng kho object mã hóa dữ liệu nó lưu: `true` hoặc `1` là có; bỏ trống hay giá trị khác là không, và khi đó không tải được tệp mới vào hồ sơ nhân viên (tệp đã có vẫn xem, tải, sửa, xóa được). Giá trị khác `true`, `1`, `false`, `0` bị cảnh báo một lần trong log. Đặt `true` với Cloudflare R2; **bỏ trống** với kho self-host của repository này (ghi không mã hóa). Nx không kiểm tra lời khai, và đổi giá trị không làm gì với tệp đã lưu | `true` |
| `NX_SERVER_COUNTRY` | Variable | Optional (mặc định deploy tự tra) | deploy.yml, host | Mã quốc gia 2 chữ cái (ISO 3166-1) nơi lưu lượng của server đi ra. Xem mục "Quốc gia của server" | `VN` |
| `FCM_PROJECT_ID` | Variable | Optional (push FCM) | Nx.FCM | Firebase console → Project settings | `nx-push-prod` |
| `APNS_KEY_ID` | Variable | Optional (push APNs) | Nx.FCM | Apple Developer → Keys | `ABC123DEFG` |
| `APNS_TEAM_ID` | Variable | Optional (push APNs) | Nx.FCM | Apple Developer → Membership | `TEAM123456` |
| `APNS_BUNDLE_ID` | Variable | Optional (push APNs) | Nx.FCM | Bundle id của app iOS (hoặc macOS — dùng làm `apns-topic`; xem `push-providers.md`) | `com.example.nx` |
| `APNS_USE_SANDBOX` | Variable | Optional (mặc định `false`) | Nx.FCM | `true` cho staging | `false` |
| `WNS_CLIENT_ID` | Variable | Optional (push WNS) | Nx.FCM | Microsoft Partner Center → app → WNS | `ms-app://…` |
| `ADMIN_PAGES_PROJECT` | Variable | Required for admin portal | deploy-admin.yml | Tên project Cloudflare Pages (Direct Upload) của environment | `nx-admin-staging` |
| `ADMIN_WEBSOCKET_URL` | Variable | Optional (khuyến nghị cho production) | deploy-admin.yml | URL `wss://` công khai của `Nx.Host` qua tunnel; để trống thì portal mở màn hình chọn server; nếu đặt, phải là `wss://` hợp lệ (được kiểm tra nghiêm ngặt khi build) | `wss://nx-staging.example.com/ws/` |
| `ADMIN_SERVER_PUBLIC_KEY` | Variable | Optional (khuyến nghị cho production) | deploy-admin.yml | Khóa công khai X25519 của `Nx.Host` (log khi khởi động); khác nhau theo environment; để trống thì trình duyệt yêu cầu xác nhận khóa của server; nếu đặt, phải là 64 ký tự hex (kiểm tra nghiêm ngặt khi build) | `0123456789abcdef…` (64 hex, ví dụ giả) |
| `ADMIN_ORGANIZATION_SLUG` | Variable | Optional | deploy-admin.yml | Slug tổ chức điền sẵn ở form đăng nhập; bỏ trống thì form hỏi | `acme` |
| `ADMIN_STORAGE_ORIGIN` | Variable | Optional (bỏ trống thì cổng không chuyển tệp) | deploy-admin.yml | Địa chỉ lưu trữ duy nhất mà cổng được gửi và nhận logo cùng tệp của hồ sơ nhân viên, và tải về ảnh đại diện: origin của link đã ký, dạng `https://host[:port]` (xem `admin-portal.md`) | `https://files-staging.example.com` |
| `ADMIN_LEGAL_OPERATOR_NAME` | Variable | Optional (cảnh báo khi trống; cần cho Meta) | deploy-admin.yml | Tên pháp lý của bên vận hành, hiển thị trên /privacy/ và /data-deletion/ (1-200 ký tự) | `Công ty TNHH Ví dụ` |
| `ADMIN_LEGAL_OPERATOR_ADDRESS` | Variable | Optional (cảnh báo khi trống; cần cho Meta) | deploy-admin.yml | Địa chỉ liên hệ bưu chính của bên vận hành (1-300 ký tự) | `1 Đường A, Quận B, TP. C` |
| `ADMIN_LEGAL_CONTACT_EMAIL` | Variable | Optional (cảnh báo khi trống; cần cho Meta) | deploy-admin.yml | E-mail tiếp nhận yêu cầu về dữ liệu cá nhân (đúng định dạng e-mail); Meta yêu cầu có liên hệ | `privacy@example.com` |
| `ADMIN_LEGAL_EFFECTIVE_DATE` | Variable | Optional (cảnh báo khi trống; cần cho Meta) | deploy-admin.yml | Ngày hiệu lực `YYYY-MM-DD`; bỏ trống thì dùng ngày UTC của lần deploy | `2026-12-21` |
| `ADMIN_LEGAL_BACKUP_RETENTION` | Variable | Optional (cảnh báo khi trống; cần cho Meta) | deploy-admin.yml | Thời hạn bản sao lưu còn giữ dữ liệu đã xoá (1-120 ký tự, theo `restore.md`) | `about 35 days` |
| `NX_BACKUP_S3_ENDPOINT` | Variable | Optional (khuyến nghị mạnh trên production) | db-backup | Endpoint S3 off-site, **chỉ `https://`** (ví dụ R2 của một tài khoản/bucket riêng); không được là `object-storage` trong stack | `https://<account>.r2.cloudflarestorage.com` |
| `NX_BACKUP_S3_BUCKET` | Variable | Optional (khuyến nghị mạnh trên production) | db-backup | Bucket riêng cho sao lưu, **khác `NX_S3_BUCKET`** (guard từ chối nếu trùng); không public | `nx-backup-prod` |
| `NX_BACKUP_S3_REGION` | Variable | Optional (khuyến nghị mạnh trên production) | db-backup | Region S3 (mặc định `auto`, đúng cho R2) | `auto` |
| `NX_BACKUP_S3_PREFIX` | Variable | Optional (khuyến nghị mạnh trên production) | db-backup | Tiền tố object trong bucket, kết thúc bằng `/` (mặc định `nx/`) | `nx/` |
| `NX_BACKUP_AT_UTC` | Variable | Optional (khuyến nghị mạnh trên production) | db-backup | Giờ UTC chạy sao lưu hằng ngày, dạng `HH:MM` (mặc định `19:00` = 02:00 giờ Việt Nam) | `19:00` |
| `NX_BACKUP_KEEP_DAILY` | Variable | Optional (khuyến nghị mạnh trên production) | db-backup | Số ngày giữ bản sao lưu hằng ngày (mặc định 7, tối thiểu 1) | `7` |
| `NX_BACKUP_KEEP_WEEKLY` | Variable | Optional (khuyến nghị mạnh trên production) | db-backup | Số bản hằng tuần giữ thêm (mặc định 4) | `4` |
| `NX_BACKUP_KEEP_MONTHLY` | Variable | Optional (khuyến nghị mạnh trên production) | db-backup | Số bản hằng tháng giữ thêm (mặc định **0** để nằm trong cửa sổ 35 ngày của PDP; đặt lớn hơn là quyết định có chủ đích của vận hành, xem `restore.md`) | `0` |
| `NX_BACKUP_KEEP_PREDEPLOY` | Variable | Optional (khuyến nghị mạnh trên production) | db-backup | Số bản sao lưu trước deploy giữ lại (mặc định 3, tối thiểu 1) | `3` |

### Sau prompt 750: kiểm chứng bình chọn của nhóm Zalo

Kiểm chứng tuỳ chọn (tính năng đã bật sẵn). Làm lần lượt trên một nhóm thử, có thêm một người thứ hai, bằng một tài khoản Zalo chấp nhận mất được.

1. Đặt `NX_ZALO_LOG_CONTENT_SHAPES=1` rồi deploy. Người thứ hai tạo một bình chọn trên điện thoại, bỏ phiếu, đổi phiếu, rút phiếu, thêm một lựa chọn và kết thúc bình chọn. Gửi lại các dòng log (chỉ có tên trường, không có giá trị).
2. Trong Nx chỉ có một thẻ bình chọn và một lần đánh dấu chưa đọc; các lần bỏ phiếu không tạo thêm tin nhắn.
3. So sánh lựa chọn, số phiếu và lựa chọn của chính tài khoản với điện thoại. Làm lại với bình chọn ẩn danh, bình chọn giấu kết quả, bình chọn có giờ kết thúc và bình chọn đã kết thúc.
4. Thu hồi tin bình chọn rồi bỏ phiếu lần nữa: thẻ bình chọn không quay lại.

Xong bước 1 thì tắt `NX_ZALO_LOG_CONTENT_SHAPES`.

### Sau prompt 751: kiểm chứng việc bỏ phiếu, kết thúc và tạo bình chọn

Kiểm chứng tuỳ chọn, làm sau khi các bước của prompt 750 đã đúng. Dùng cùng nhóm thử và tài khoản Zalo chấp nhận mất được.

5. Trong Nx bỏ một phiếu, đổi phiếu, chọn hai lựa chọn rồi rút phiếu; sau mỗi lần, so với điện thoại.
6. Bỏ phiếu trên điện thoại, rồi bỏ phiếu trong Nx mà không tải lại. Nx phải báo bình chọn đã thay đổi và không gửi gì.
7. Tạo một bình chọn từ Nx: trên điện thoại chỉ có đúng một bình chọn, trong Nx chỉ có một thẻ.
8. Kết thúc bình chọn đó trong Nx và kiểm tra trên điện thoại.
9. Theo dõi tài khoản một ngày xem có cảnh báo nào của Zalo không. Có cảnh báo thì đặt `NX_CHANNEL_POLL_ACTIONS_ENABLED=0`.

### Job dọn dữ liệu (retention)

Job retention của `Nx.Host` (biến `NX_RETENTION_*`, xem `deploy/.env.example`) xóa các dòng hàng đợi push sau 7 ngày.

### Biến đọc từ môi trường container nhưng cố ý không chuyển tiếp qua compose/workflow

Các biến sau được code đọc trực tiếp; mặc định đủ dùng nên compose và deploy workflow không chuyển tiếp chúng: `NX_WS_PATH` (host, đường dẫn WebSocket), `NX_ZALO_SWEEP_SECONDS` (connector-zalo, mặc định 30, từ 1 đến 120; ngoài khoảng này connector không khởi động), `NX_ZALO_MAX_ACCOUNTS` (connector-zalo, mặc định 50), `NX_ZALO_SEND_MIN_INTERVAL_MS` (connector-zalo, mặc định 1500), `NX_ZALO_CALL_TIMEOUT_SECONDS` (connector-zalo, mặc định 30, tối đa 40), `NX_POSTGRES_MAX_AUTO_PREPARE` và `NX_POSTGRES_AUTO_PREPARE_MIN_USAGES` (host/satellites, xem `README.md`), `NX_LOCAL_STORAGE_DIR` (sidecar, chỉ dùng khi phát triển), `NX_MESSENGER_SWEEP_SECONDS` (connector-messenger, mặc định 30, từ 1 đến 120; ngoài khoảng này connector không khởi động), `NX_MESSENGER_CALL_TIMEOUT_SECONDS` (connector-messenger, mặc định 30, tối đa 40), `NX_MESSENGER_GRAPH_VERSION` (connector-messenger, mặc định `v27.0`), `NX_MESSENGER_GRAPH_BASE_URL` (connector-messenger, mặc định `https://graph.facebook.com/`). Token Page không có biến môi trường thay thế: chỉ đọc từ cơ sở dữ liệu (mã hóa bằng `NX_PAGE_TOKEN_KEY`).

Environment `production` phải bật **Required reviewers** (Settings → Environments → production); workflow `deploy.yml` không và không được bỏ qua bước phê duyệt này.
