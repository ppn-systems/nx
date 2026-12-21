# Cổng quản trị (Cloudflare Pages)

Cổng quản trị (`wasm/Nx.Web`) là một **site tĩnh** Blazor WebAssembly, không có code phía máy chủ. Trình duyệt tải site từ Cloudflare Pages rồi kết nối thẳng tới `Nx.Host` bằng WebSocket `wss://`; ưu tiên khóa công khai X25519 ghim sẵn trong cấu hình (`ADMIN_SERVER_PUBLIC_KEY`), hoặc yêu cầu người dùng xác nhận mã đối chiếu TOFU khi để trống.

Triển khai **chỉ chạy tay**: workflow `.github/workflows/deploy-admin.yml` (`workflow_dispatch`) không chạy khi push hay PR.

## Thiết lập một lần

1. Cloudflare → Workers & Pages → Create → Pages → **Direct Upload** (không nối Git). Tạo một project cho mỗi environment (ví dụ `nx-admin-staging`, `nx-admin-production`).
2. Gắn custom domain cho từng project (ví dụ `admin-staging.example.com`, `admin.example.com`). Nhánh production của Pages là `main`, preview/staging là `staging`; gắn domain staging vào nhánh `staging`.
3. Tạo API token chỉ với quyền **Account · Cloudflare Pages · Edit** trên đúng account này.
4. Trong GitHub, mỗi environment (`staging`, `production`) đặt:
   - Secrets: `CLOUDFLARE_API_TOKEN`, `CLOUDFLARE_ACCOUNT_ID`.
   - Variables: `ADMIN_PAGES_PROJECT` (bắt buộc); `ADMIN_WEBSOCKET_URL`, `ADMIN_SERVER_PUBLIC_KEY`, `ADMIN_ORGANIZATION_SLUG` (đều tùy chọn).

   Chi tiết từng tên: `secrets-and-variables.md`. Workflow này không dùng secret nào của `deploy.yml` (không SSH, không tunnel token).

## Khóa công khai của máy chủ

`ADMIN_SERVER_PUBLIC_KEY` là **tùy chọn** (khuyến nghị đặt cho production). Khi để trống, lần truy cập đầu tiên trên mỗi trình duyệt sẽ hiển thị mã đối chiếu để người dùng xác nhận; nếu khóa của máy chủ đổi sau đó, cổng bị chặn cho đến khi người dùng chọn "Quên máy chủ này". Khi đặt, khóa này luôn được ưu tiên. Giá trị là khóa X25519 của `Nx.Host`, đúng **64 ký tự hex**. Lấy từ log của `Nx.Host` lúc khởi động (cùng khóa mà ứng dụng desktop hiển thị khi kết nối lần đầu). Mỗi environment có máy chủ và khóa riêng nên phải đặt riêng. Khóa được lưu trong volume `nx_host_identity` và giữ nguyên qua các lần redeploy; chỉ đổi nếu volume bị xóa. Khóa và URL là giá trị công khai (được gửi tới mọi trình duyệt) nên là Variable, không phải Secret. Không commit khóa thật vào repository; ví dụ trong tài liệu chỉ là giá trị giả.

`ADMIN_WEBSOCKET_URL` là **tùy chọn** và là máy chủ mặc định. Khi để trống, lần truy cập đầu tiên trên mỗi trình duyệt cổng mở màn hình chọn máy chủ (người dùng nhập địa chỉ `wss://`), và nhớ lựa chọn trong trình duyệt. Khi đặt, giá trị phải có dạng `wss://host[:port][/path]`, ví dụ `wss://nx-staging.example.com/ws/`; hostname này phải đi qua Cloudflare Tunnel tới `Nx.Host` (xem `cloudflare-tunnel.md`). Để trống cả URL lẫn khóa vẫn hợp lệ, nhưng **production nên đặt cả hai** (không phải gõ địa chỉ và khóa được ghim sẵn).

## Cho phép origin của cổng quản trị

Trình duyệt gửi header `Origin` (ví dụ `https://admin-staging.example.com`) khi nâng cấp WebSocket, và bất kỳ trang web nào cũng có thể mở WebSocket tới `Nx.Host`. Đặt biến môi trường `NX_WS_ALLOWED_ORIGINS` của `Nx.Host` để chỉ cho phép đúng origin của cổng quản trị.

- `NX_WS_ALLOWED_ORIGINS` là **Variable, không phải Secret** (origin là giá trị công khai). Biến này được truyền qua `deploy/.env.example` và `deploy/docker-compose.yml` cho service host.
- Giá trị là danh sách phân tách bằng dấu phẩy gồm các origin chính xác dạng `scheme://host[:port]`, **phải đúng origin của site Cloudflare Pages** (không có đường dẫn, query hay fragment; dấu `/` cuối được bỏ qua).
  - Staging: `NX_WS_ALLOWED_ORIGINS=https://admin-staging.example.com`
  - Production: `NX_WS_ALLOWED_ORIGINS=https://admin.example.com`
- **Wildcard bị từ chối**: `*` hoặc bất kỳ mục nào chứa `*` làm `Nx.Host` không khởi động được, thông báo lỗi nêu tên biến. `http` chỉ được chấp nhận cho `localhost`, `127.0.0.1` và `[::1]`.
- Ứng dụng native (desktop, mobile) không gửi `Origin` nên vẫn kết nối bình thường khi danh sách không rỗng.
- Để trống nghĩa là không kiểm tra origin; ở `Production`/`Staging`, `Nx.Host` ghi một cảnh báo khi khởi động nhắc rằng trình duyệt từ mọi origin đều được chấp nhận cho tới khi đặt biến này.

## Chọn máy chủ khác

Cổng quản trị cho phép người dùng nhập máy chủ khác ngay trên màn hình đăng nhập. Mọi `Nx.Host` mà cổng có thể kết nối tới đều phải liệt kê origin của cổng trong `NX_WS_ALLOWED_ORIGINS`. `ADMIN_WEBSOCKET_URL` giờ chỉ là máy chủ mặc định; CSP production là `connect-src 'self' wss:`, và khóa máy chủ cũng như phiên đăng nhập được lưu riêng cho từng máy chủ.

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
- **“Cấu hình máy chủ không hợp lệ”:** `ADMIN_SERVER_PUBLIC_KEY` có giá trị nhưng không phải 64 hex, hoặc `ADMIN_WEBSOCKET_URL` có giá trị nhưng không phải `wss://` (để trống thì không lỗi). Sửa Variable rồi deploy lại.
- **Không kết nối được:** hostname của `ADMIN_WEBSOCKET_URL` phải được tunnel chuyển tới `Nx.Host`; kiểm tra khóa đúng environment, và xem mục “Cho phép origin của cổng quản trị” ở trên.

## Kiểm tra sau lần deploy staging đầu tiên

```bash
curl -sI https://admin-staging.example.com/appsettings.json | grep -i cache-control   # no-cache
curl -sI https://admin-staging.example.com/version.json     | grep -i cache-control   # no-cache
curl -sI https://admin-staging.example.com/                 | grep -i content-security-policy
```
