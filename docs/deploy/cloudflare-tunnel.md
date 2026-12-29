# Cloudflare Tunnel

Không mở cổng web nào trên host (`ws.`/`files.` đi qua tunnel); cổng inbound duy nhất là SSH cho deploy, xem `host-hardening.md`. Mỗi environment có **một tunnel riêng**.

## 1. Tạo tunnel

Zero Trust → Networks → Tunnels → Create tunnel (Cloudflared) → đặt tên `nx-staging` / `nx-production`. Sao chép token → secret `CLOUDFLARE_TUNNEL_TOKEN` của environment tương ứng.

Service `cloudflared` thuộc compose profile `tunnel`. `remote-deploy.sh` tự bật profile khi có token; chạy tay thì dùng `docker compose --profile tunnel up -d`. Không có token thì server không truy cập được từ bên ngoài.

## 2. Public hostnames (ingress)

| Hostname | Service |
|:--|:--|
| `ws.<domain>` | `http://host:57300` (bật WebSockets; đổi cổng nếu đặt `NX_WS_PORT`) |
| `files.<domain>` | `http://sidecar:8080` |
| `files-<env>.<domain>` | `http://object-storage:8333` (chỉ khi self-host storage; **không** ghi đè `httpHostHeader`; **không** đặt Cloudflare Access cho hostname này vì presigned URL chính là cơ chế xác thực) |

Server riêng của một thương hiệu dùng đúng `defaultServerHost` trong `brands/<slug>/brand.json` thay cho `ws.<domain>`: xem [brand-server.md](brand-server.md).

## 3. Kiểm tra

- Tunnel `Healthy` trong dashboard.
- Sau deploy: `curl -fsS https://files.<domain>/healthz` trả 200.
- Sau deploy, kiểm tra IP thật của client (xem mục 4): mở WebSocket từ hai mạng khác nhau; host không còn thấy một địa chỉ duy nhất. Nếu kết nối từ nhiều người dùng vẫn bị giới hạn như một peer, kiểm tra địa chỉ container `cloudflared` có đúng `172.30.77.250` không (`docker inspect`).

## 4. IP thật của client

Toàn bộ lưu lượng công khai đi vào qua container `cloudflared`, nên nếu không cấu hình gì thì `Nx.Host` chỉ thấy một địa chỉ (của `cloudflared`) và các giới hạn theo IP của Nalix (số kết nối mỗi IP, tốc độ kết nối) áp dụng chung cho mọi người dùng.

- Compose ghim mạng dự án `nx_default` vào subnet `172.30.77.0/24` và gán `cloudflared` địa chỉ cố định `172.30.77.250`. Địa chỉ nằm cao trong subnet vì Docker cấp cho các container khác địa chỉ trống thấp nhất và `cloudflared` khởi động sau cùng.
- `Nx.Host` chỉ tin header `CF-Connecting-IP` khi peer TCP nằm trong `NX_TRUSTED_PROXIES` (mặc định compose: `172.30.77.250/32`). Header đến từ peer khác sẽ bị từ chối ngay ở bước nâng cấp WebSocket (`RequireTrustedProxy = true`). Không chấp nhận CIDR quá rộng: prefix tối thiểu `/8` (IPv4) và `/16` (IPv6).
- Đổi địa chỉ proxy: sửa **đồng thời** `NX_TRUSTED_PROXIES` và `ipv4_address` của `cloudflared` trong `deploy/docker-compose.yml` (cùng nằm trong subnet đã ghim).
- Nếu `NX_TRUSTED_PROXIES` đã được đặt tay (GitHub Variable hoặc `.env`) bằng địa chỉ mặc định của `cloudflared` ở bản trước, hãy **xoá giá trị đó** (để dùng mặc định) hoặc đổi thành `172.30.77.250/32`; nếu không, host từ chối mọi kết nối đi qua tunnel.
- Self-host sau proxy khác: đặt `NX_TRUSTED_PROXIES` là địa chỉ/CIDR của proxy đó và `NX_CLIENT_IP_HEADER` là `XForwardedFor` hoặc `XRealIp` (mặc định `CfConnectingIp`; `Auto` cũng được).
- Danh sách được ghi vào `nx_trusted_proxies.txt` trong thư mục cấu hình Nalix (`/tmp/nx-nalix/config`, theo `NALIX_BASE_PATH=/tmp/nx-nalix` trong compose) mỗi lần host khởi động; khi `NX_TRUSTED_PROXIES` rỗng file được ghi rỗng.
- **Lần deploy đầu tiên** sau thay đổi này: Docker tạo lại mạng `nx_default` vì subnet được ghim, các container khởi động lại ngắn.

## 5. Webhook Messenger

- URL callback Meta: `https://files.<domain>/webhooks/facebook`, đi qua entry sẵn có `files.<domain>` → `http://sidecar:8080`. Không thêm hostname hay ingress mới.
- **Không** áp Cloudflare Access cho `files.<domain>` tại đường dẫn `/webhooks/facebook`: Meta không qua được Access; `X-Hub-Signature-256` (và verify token ở `GET`) là cơ chế xác thực.
- Sidecar chỉ phơi ra presign, `/healthz` và `/webhooks/facebook` (theo AGENTS.md); thay đổi này không thêm route nào khác.
- Tùy chọn: thêm quy tắc Cloudflare WAF chỉ cho `GET`/`POST` trên `/webhooks/facebook` (không bắt buộc, không thể ép buộc từ repository).
- Kiểm tra (không dùng verify token thật trong lịch sử shell): `curl -fsS "https://files.<domain>/webhooks/facebook?hub.mode=subscribe&hub.verify_token=wrong&hub.challenge=1"` phải trả `403`.
