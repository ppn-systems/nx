# Cổng quản trị (Cloudflare Pages)

Cổng quản trị (`wasm/Nx.Web`) là một **site tĩnh** Blazor WebAssembly, không có code phía máy chủ. Trình duyệt tải site từ Cloudflare Pages rồi kết nối thẳng tới `Nx.Host` bằng WebSocket `wss://`; ưu tiên khóa công khai X25519 ghim sẵn trong cấu hình (`ADMIN_SERVER_PUBLIC_KEY`), hoặc yêu cầu người dùng xác nhận mã đối chiếu TOFU khi để trống.

Triển khai **chỉ chạy tay**: workflow `.github/workflows/deploy-admin.yml` (`workflow_dispatch`) không chạy khi push hay PR.

## Thiết lập một lần

1. Cloudflare → Workers & Pages → Create → Pages → **Direct Upload** (không nối Git). Tạo một project cho mỗi environment (ví dụ `nx-admin-staging`, `nx-admin-production`).
2. Gắn custom domain cho từng project (ví dụ `admin-staging.example.com`, `admin.example.com`). Nhánh production của Pages là `main`, preview/staging là `staging`; gắn domain staging vào nhánh `staging`.
3. Tạo API token chỉ với quyền **Account · Cloudflare Pages · Edit** trên đúng account này.
4. Trong GitHub, mỗi environment (`staging`, `production`) đặt:
   - Secrets: `CLOUDFLARE_API_TOKEN`, `CLOUDFLARE_ACCOUNT_ID`.
   - Variables: `ADMIN_PAGES_PROJECT` (bắt buộc); `ADMIN_WEBSOCKET_URL`, `ADMIN_SERVER_PUBLIC_KEY`, `ADMIN_ORGANIZATION_SLUG`, `ADMIN_STORAGE_ORIGIN` (đều tùy chọn).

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

## CRM trên cổng

Mục `CRM` gồm `Khách hàng` (bảng theo bước và danh sách, mỗi khách có một hồ sơ), `Việc cần làm`, `Số liệu` và `Quy trình`. Menu chỉ hiện `Quy trình` cho người có quyền `omnichannel.conversation.assign`; người khác mở địa chỉ của trang thì thấy các quy trình mà máy chủ gửi cho họ và không đổi được gì ngoài quyền của mình. Ai có quyền `omnichannel.conversation.read` đều vào được cổng và thấy CRM; không có `omnichannel.conversation.handle` thì chỉ xem. Máy chủ kiểm tra mọi quyền và quyết định ai thấy khách nào. CRM không hiện tin nhắn hay nội dung trò chuyện, không lưu gì về khách trong trình duyệt, và chỉ hiện số điện thoại trên hồ sơ, sau khi bấm "Hiện số".

Thứ tự triển khai khi giao thức đổi (cổng có quy trình, từ prompt 709 trở đi):

- `Nx.Host` và cổng được build từ các commit có cùng dạng gói tin, deploy nối tiếp nhau, **Host trước**; sau đó thành viên tải lại các tab cổng đang mở.
- Cổng đã chứa 709 đi cùng Host. Cổng có nhiều quy trình (711) chỉ deploy khi thành viên đã có ứng dụng của 710: ứng dụng cũ không còn thấy khách nằm ở quy trình thứ hai.
- Không được để một cổng cũ hơn 709 chạy, hay quay lui về nó, bên cạnh Host đã có 709: kiểm tra phiên bản không chặn được trường hợp này.

## Chuyển tệp: logo của tổ chức, tệp của hồ sơ nhân viên và ảnh đại diện

Cổng gửi và nhận logo của tổ chức và tệp của hồ sơ nhân viên, chỉ tải về (không bao giờ tải lên) ảnh đại diện thành viên tự đặt và tệp của thư viện tệp, và không chuyển tệp nào khác, trực tiếp giữa trình duyệt và **một** địa chỉ lưu trữ đặt lúc deploy. `Nx.Host` đổi ticket lấy link đã ký và gửi link cho cổng qua Nalix; Sidecar không thêm route hay CORS nào. Không đặt `ADMIN_STORAGE_ORIGIN` thì trang Cài đặt báo rằng logo được đổi trong ứng dụng, thẻ tệp của hồ sơ nhân viên báo rằng cổng chưa được cài đặt nơi chuyển tệp, và cổng không gửi gì.

Tệp của hồ sơ nhân viên cần cả `ADMIN_STORAGE_ORIGIN` và `NX_STORAGE_ENCRYPTED_AT_REST` trên host (mô tả trong [`secrets-and-variables.md`](secrets-and-variables.md)): thiếu biến đầu thì không xem, tải lên hay tải xuống được, thiếu biến sau thì không nhận tệp mới.

Trang "Thư viện tệp" (chỉ người được cấp quyền `compliance.file.read` thấy; tệp của kênh riêng và của tin nhắn 1-1 không mở được; người có thêm quyền `compliance.file.delete` chọn và xóa được tệp của tin nhắn trong kênh và tin nhắn 1-1) dùng chính địa chỉ lưu trữ này và chính quy tắc CORS của kho ở dưới (đọc bằng `GET` từ origin của cổng): không có biến hay cài đặt mới. Không đặt `ADMIN_STORAGE_ORIGIN` thì trang vẫn liệt kê tệp và nói vì sao không mở được. Trang tự tải ảnh nhỏ (ảnh không quá 3 MB) của những thẻ đang trên màn hình, tối đa ba ảnh cùng lúc và 200 MB mỗi lần đăng nhập; mọi tệp khác chỉ tải khi bấm. Mỗi link đều được ghi vào nhật ký.

### Ảnh đại diện

Ảnh đại diện cần `ADMIN_STORAGE_ORIGIN`; không đặt thì mọi nơi hiện chữ cái đầu của tên. Cổng chỉ tải ảnh của vòng tròn đang ở trên màn hình, tối đa ba ảnh cùng lúc; sau 200 MB kể từ lúc đăng nhập chỉ còn ảnh ở đầu trang của một người được tải, và cổng giữ trong bộ nhớ tối đa 1000 bản nhỏ 96 điểm ảnh. Chỗ nào cũng chỉ thấy chữ cái đầu: kiểm tra `Nx.Host` đã ở phiên bản này, `ADMIN_STORAGE_ORIGIN` và CORS của kho.

`Nx.Host` và cổng được deploy cùng nhau, Host trước: cổng và Host khác phiên bản không đọc được danh sách nhân sự của nhau.

### `ADMIN_STORAGE_ORIGIN`

Giá trị là origin của link đã ký: `https://host[:port]`, chữ thường ASCII, không đường dẫn, không dấu `/` cuối, không wildcard, không `:443`. Giá trị sai làm deploy thất bại (lỗi nêu tên biến, không in giá trị). Đây không phải lúc nào cũng là `NX_S3_PUBLIC_ENDPOINT` (bỏ trống thì là `NX_S3_ENDPOINT`):

| Kho | Link đã ký có origin |
|:--|:--|
| R2, `NX_S3_FORCE_PATH_STYLE=true` (mặc định) | host của account: `https://<account>.r2.cloudflarestorage.com` |
| Bất kỳ kho nào, `NX_S3_FORCE_PATH_STYLE=false` | bucket là một phần của host: `https://<bucket>.<host của endpoint>` |
| Self-host SeaweedFS | `https://files-<env>.<domain>` (**không phải** `files.<domain>`, đó là Sidecar) |

Một origin bao gồm mọi bucket phía sau nó. Với host theo vùng dùng chung cho nhiều khách hàng, đặt `NX_S3_FORCE_PATH_STYLE=false` và dùng host có tên bucket.

Workflow thêm origin này vào `connect-src` ngay sau `wss:` (không chỉ thị nào khác đổi) và ghi `Storage:Origin` vào `appsettings.json`. Build id khi đó là 12 ký tự đầu của commit SHA, một dấu `-` và 8 ký tự băm của origin, nên trình duyệt đang giữ shell cũ (với CSP cũ) cũng nhận bản mới khi chỉ đổi biến.

### CORS của kho

- **Self-host:** `object-storage` nhận `NX_WS_ALLOWED_ORIGINS` và chỉ trả lời CORS cho các origin đó. Biến trống thì SeaweedFS giữ mặc định (mọi origin); link vẫn phải có chữ ký.
- **R2:** workflow không đặt CORS. Cloudflare → R2 → bucket → Settings → CORS Policy, dán (thay bằng đúng origin của cổng ở environment này):

```json
[
  {
    "AllowedOrigins": ["https://admin.example.com"],
    "AllowedMethods": ["GET", "PUT"],
    "AllowedHeaders": ["content-type", "if-none-match"]
  }
]
```

### Thứ tự thực hiện, cho từng environment

1. Self-host: kiểm tra `NX_WS_ALLOWED_ORIGINS` có đúng origin của cổng. R2: dán CORS policy ở trên lên bucket.
2. Deploy `Nx.Host` của phiên bản này (self-host: lần deploy này khởi động lại kho với các origin đó).
3. Xác định origin của link đã ký theo bảng trên và đặt `ADMIN_STORAGE_ORIGIN`.
4. Chạy **Deploy admin portal**.
5. Đổi logo trong cổng.

### Giới hạn

- Link là một thông tin xác thực, có hạn 5 phút. Cổng không ghi link vào log, địa chỉ trang hay bộ nhớ của trình duyệt, nhưng trình duyệt có thể tự ghi dòng lỗi về một request hỏng.
- Máy chủ thương hiệu không có cổng riêng thì không chuyển tệp được: người dùng gõ địa chỉ máy chủ khác vào một cổng sẽ thấy link của máy chủ đó bị từ chối. Logo được đổi trong ứng dụng.

## Trang pháp lý (Privacy Policy và Data Deletion Instructions)

> **Bắt buộc: luật sư phải rà soát `/privacy/` và `/data-deletion/` trước khi gửi hai URL cho Meta.** Cảnh báo này chỉ nằm ở tài liệu này và mô tả PR, không nằm trên trang công khai.

Cổng quản trị xuất bản hai trang tĩnh, chỉ tiếng Anh, không chạy Blazor, không script, không cần đăng nhập và không hiện lời nhắc TOFU:

- `https://<origin>/privacy/`: dán vào Meta for Developers > App settings > Basic > **Privacy Policy URL**.
- `https://<origin>/data-deletion/`: dán vào Meta for Developers > App settings > Basic > **User data deletion** > **Data deletion instructions URL** (đây là URL hướng dẫn, **không** phải callback).

Hai trang là tệp tĩnh dạng `dir/index.html`, được `wasm/Nx.Web/deploy/render-legal-pages.sh` điền thông tin lúc deploy từ năm GitHub Variable công khai (không phải secret, không phải khóa của `deploy/.env.example` vì đó là cấu hình `Nx.Host`): `ADMIN_LEGAL_OPERATOR_NAME`, `ADMIN_LEGAL_OPERATOR_ADDRESS`, `ADMIN_LEGAL_CONTACT_EMAIL`, `ADMIN_LEGAL_EFFECTIVE_DATE`, `ADMIN_LEGAL_BACKUP_RETENTION`. Chính sách giống `ADMIN_WEBSOCKET_URL`: biến trống chỉ **cảnh báo** (trang dùng câu thay thế chung, không còn `{{`), biến sai định dạng làm deploy **thất bại** (không in lại giá trị). Khoảng trắng và xuống dòng ở đầu và cuối mỗi giá trị được bỏ trước khi kiểm tra (giá trị chỉ có khoảng trắng được coi là trống); ký tự điều khiển nằm giữa giá trị vẫn bị từ chối. Ở `production`, thiếu biến nghĩa là trang chưa sẵn sàng để nộp cho Meta. Service worker bỏ qua hai đường dẫn này (`NOT_ASSETS` và nhánh bỏ qua navigate), nên trình duyệt luôn tải từ mạng.

Kiểm tra sau deploy:

```bash
curl -sI https://<origin>/privacy/ | head -1          # kỳ vọng 200
curl -s https://<origin>/privacy/ | grep -c '{{'       # kỳ vọng 0
curl -s https://<origin>/data-deletion/ | grep -c '<script'   # kỳ vọng 0
curl -s https://<origin>/privacy/ | grep -o '<title>[^<]*'    # khác "Nx Admin": là trang pháp lý, không phải SPA shell
```

Các điểm luật sư phải xác nhận: (1) điều khoản vai trò controller/processor; (2) điều khoản giới hạn trách nhiệm theo phí đã trả; (3) luật áp dụng và nơi giải quyết tranh chấp (có cần trọng tài không); (4) hồ sơ/thủ tục chuyển dữ liệu xuyên biên giới; (5) đường dẫn menu Facebook để gỡ ứng dụng (thay đổi theo thời gian, kiểm tra lại lúc nộp); (6) câu nói nhân sự bên vận hành chỉ truy cập nội dung khi hỗ trợ, bảo trì, bảo mật hoặc theo luật.

Không có callback xoá dữ liệu của Meta: nó cần thêm một endpoint HTTP vào Sidecar, mà `AGENTS.md` chỉ cho Sidecar ba bề mặt (webhook Messenger, presign tệp, health).

## Chạy workflow

GitHub → Actions → **Deploy admin portal** → Run workflow:

- `target`: `staging` hoặc `production` (production yêu cầu reviewer của environment và chỉ nhận commit nằm trên nhánh mặc định).
- `ref`: để trống = nhánh đang chọn; có thể là nhánh, tag hoặc SHA.

Workflow publish `wasm/Nx.Web` với `AdminBuildId` = 12 ký tự đầu của commit SHA (thêm `-<băm của ADMIN_STORAGE_ORIGIN>` khi biến được đặt), ghi `appsettings.json` từ các Variable, kiểm tra kết quả (URL phải là `wss://`, khóa 64 hex, `version.json` và `index.html` chứa build id, không có script inline, đủ `_headers`, `_redirects`, `service-worker.js`, `service-worker-assets.js`, không có `appsettings.Development.json`), rồi chỉ upload thư mục `out/wwwroot` bằng `wrangler pages deploy`. Tóm tắt job ghi target, ref, build id và URL deployment.

## Rollback

- Chạy lại workflow với `ref` là commit/tag cũ; hoặc
- Cloudflare dashboard → project Pages → Deployments → promote một deployment cũ.

## Cách bản cập nhật tới người dùng

Mỗi bản deploy có build id riêng trong `version.json`. Trình duyệt kiểm tra `version.json` (không cache) khi mở, khi quay lại tab/online và mỗi 10 phút. Khi build id khác, service worker mới được cài và trang tự tải lại lặng lẽ (hoãn nếu đang mở hộp thoại hoặc đang gửi yêu cầu). Nếu build id không đổi thì không tải lại gì.

## Xử lý sự cố

- **Trang trắng sau deploy:** service worker cũ còn giữ bản cũ. Lần kiểm tra cập nhật kế tiếp sẽ hủy worker, xóa cache `nx-admin-*` và tải lại; có thể xóa dữ liệu site thủ công để nhanh hơn.
- **“Cấu hình máy chủ không hợp lệ”:** `ADMIN_SERVER_PUBLIC_KEY` có giá trị nhưng không phải 64 hex, hoặc `ADMIN_WEBSOCKET_URL` có giá trị nhưng không phải `wss://` (để trống thì không lỗi). Sửa Variable rồi deploy lại.
- **Không kết nối được:** hostname của `ADMIN_WEBSOCKET_URL` phải được tunnel chuyển tới `Nx.Host`; kiểm tra khóa đúng environment, và xem mục “Cho phép origin của cổng quản trị” ở trên.

- **Console báo “blocked by CSP” (vi phạm `connect-src`):** `ADMIN_STORAGE_ORIGIN` không đúng origin của link, hoặc store chuyển hướng sang địa chỉ khác.
- **Console báo “blocked by CORS policy”:** kho chưa cho phép origin của cổng: xem “CORS của kho” (self-host: `NX_WS_ALLOWED_ORIGINS` rồi deploy lại Host).
- **Trang báo không chuyển được tệp của máy chủ này:** link có origin khác `ADMIN_STORAGE_ORIGIN` (sai giá trị, hoặc người dùng đang kết nối máy chủ khác).

## Kiểm tra sau lần deploy staging đầu tiên

```bash
curl -sI https://admin-staging.example.com/appsettings.json | grep -i cache-control   # no-cache
curl -sI https://admin-staging.example.com/version.json     | grep -i cache-control   # no-cache
curl -sI https://admin-staging.example.com/                 | grep -i content-security-policy
```
