# Cổng quản trị (Cloudflare Pages)

Cổng quản trị (`wasm/Nx.Web`) là một **site tĩnh** Blazor WebAssembly, không có code phía máy chủ. Trình duyệt tải site từ Cloudflare Pages rồi kết nối thẳng tới `Nx.Host` bằng WebSocket `wss://`, ghim khóa công khai X25519 của máy chủ trong cấu hình (không có hộp thoại TOFU trong trình duyệt).

Triển khai **chỉ chạy tay**: workflow `.github/workflows/deploy-admin.yml` (`workflow_dispatch`) không chạy khi push hay PR.

## Thiết lập một lần

1. Cloudflare → Workers & Pages → Create → Pages → **Direct Upload** (không nối Git). Tạo một project cho mỗi environment (ví dụ `nx-admin-staging`, `nx-admin-production`).
2. Gắn custom domain cho từng project (ví dụ `admin-staging.example.com`, `admin.example.com`). Nhánh production của Pages là `main`, preview/staging là `staging`; gắn domain staging vào nhánh `staging`.
3. Tạo API token chỉ với quyền **Account · Cloudflare Pages · Edit** trên đúng account này.
4. Trong GitHub, mỗi environment (`staging`, `production`) đặt:
   - Secrets: `CLOUDFLARE_API_TOKEN`, `CLOUDFLARE_ACCOUNT_ID`.
   - Variables: `ADMIN_PAGES_PROJECT`, `ADMIN_WEBSOCKET_URL`, `ADMIN_SERVER_PUBLIC_KEY`, `ADMIN_ORGANIZATION_SLUG` (tùy chọn).

   Chi tiết từng tên: `secrets-and-variables.md`. Workflow này không dùng secret nào của `deploy.yml` (không SSH, không tunnel token).

## Khóa công khai của máy chủ

`ADMIN_SERVER_PUBLIC_KEY` là khóa X25519 của `Nx.Host`, đúng **64 ký tự hex**. Lấy từ log của `Nx.Host` lúc khởi động (cùng khóa mà ứng dụng desktop hiển thị khi kết nối lần đầu). Mỗi environment có máy chủ và khóa riêng nên phải đặt riêng. Khóa và URL là giá trị công khai (được gửi tới mọi trình duyệt) nên là Variable, không phải Secret. Không commit khóa thật vào repository; ví dụ trong tài liệu chỉ là giá trị giả.

`ADMIN_WEBSOCKET_URL` phải bắt đầu bằng `wss://`, ví dụ `wss://nx-staging.example.com/ws/`; hostname này phải đi qua Cloudflare Tunnel tới `Nx.Host` (xem `cloudflare-tunnel.md`).

## Cho phép origin của cổng quản trị

Trình duyệt gửi header `Origin` (ví dụ `https://admin-staging.example.com`) khi nâng cấp WebSocket. Nalix có `NetworkWebSocketOptions.AllowedOrigins` để giới hạn origin, **không bao giờ dùng wildcard**; mỗi environment chỉ nên cho phép đúng origin của cổng quản trị tương ứng.

**Hiện trạng:** `Nx.Host` chưa có biến môi trường hay khóa cấu hình nào để đặt danh sách này. `server/Nx.Host/Startup.cs` chỉ cấu hình `Host`, `Port` và `Path` cho `NetworkWebSocketOptions`, và `HostOptions` chỉ đọc `NX_WS_HOST`, `NX_WS_PORT`, `NX_WS_PATH`. Vì vậy chưa thể ghi tên biến cần đặt, cũng chưa có Variable tương ứng trong `secrets-and-variables.md`. Việc này được theo dõi bằng issue `blocked` “Nx.Host cannot configure allowed WebSocket origins”. Khi `Nx.Host` có cài đặt này, tài liệu sẽ được bổ sung tên biến, giá trị ví dụ cho staging và production.

## Chạy workflow

GitHub → Actions → **Deploy admin portal** → Run workflow:

- `target`: `staging` hoặc `production` (production yêu cầu reviewer của environment và chỉ nhận commit nằm trên nhánh mặc định).
- `ref`: để trống = nhánh đang chọn; có thể là nhánh, tag hoặc SHA.

Workflow publish `wasm/Nx.Web` với `AdminBuildId` = 12 ký tự đầu của commit SHA, ghi `appsettings.json` từ các Variable, kiểm tra kết quả (URL phải là `wss://`, khóa 64 hex, `version.json` và `index.html` chứa build id, không có script inline, đủ `_headers`, `_redirects`, `service-worker.js`, `service-worker-assets.js`, không có `appsettings.Development.json`), rồi chỉ upload thư mục `out/wwwroot` bằng `wrangler pages deploy`. Tóm tắt job ghi target, ref, build id và URL deployment.

## Rollback

- Chạy lại workflow với `ref` là commit/tag cũ; hoặc
- Cloudflare dashboard → project Pages → Deployments → promote một deployment cũ.

## Cách bản cập nhật tới người dùng

Mỗi bản deploy có build id riêng trong `version.json`. Trình duyệt kiểm tra `version.json` (không cache) khi mở, khi quay lại tab/online và mỗi 10 phút. Khi build id khác, service worker mới được cài và trang tự tải lại lặng lẽ (hoãn nếu đang mở hộp thoại hoặc đang gửi yêu cầu). Nếu build id không đổi thì không tải lại gì.

## Xử lý sự cố

- **Trang trắng sau deploy:** service worker cũ còn giữ bản cũ. Lần kiểm tra cập nhật kế tiếp sẽ hủy worker, xóa cache `nx-admin-*` và tải lại; có thể xóa dữ liệu site thủ công để nhanh hơn.
- **“Cấu hình máy chủ không hợp lệ”:** `ADMIN_SERVER_PUBLIC_KEY` thiếu hoặc sai (phải 64 hex), hoặc `ADMIN_WEBSOCKET_URL` không phải `wss://`. Sửa Variable rồi deploy lại.
- **Không kết nối được:** hostname của `ADMIN_WEBSOCKET_URL` phải được tunnel chuyển tới `Nx.Host`; kiểm tra khóa đúng environment, và xem mục “Cho phép origin của cổng quản trị” ở trên.

## Kiểm tra sau lần deploy staging đầu tiên

```bash
curl -sI https://admin-staging.example.com/appsettings.json | grep -i cache-control   # no-cache
curl -sI https://admin-staging.example.com/version.json     | grep -i cache-control   # no-cache
curl -sI https://admin-staging.example.com/                 | grep -i content-security-policy
```
