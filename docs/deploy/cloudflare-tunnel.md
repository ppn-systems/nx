# Cloudflare Tunnel

Không mở cổng inbound nào trên host. Mỗi environment có **một tunnel riêng**.

## 1. Tạo tunnel

Zero Trust → Networks → Tunnels → Create tunnel (Cloudflared) → đặt tên `nx-staging` / `nx-production`. Sao chép token → secret `CLOUDFLARE_TUNNEL_TOKEN` của environment tương ứng.

## 2. Public hostnames (ingress)

| Hostname | Service |
|:--|:--|
| `ws.<domain>` | `http://host:57300` (bật WebSockets; đổi cổng nếu đặt `NX_WS_PORT`) |
| `files.<domain>` | `http://sidecar:8080` |
| `files-<env>.<domain>` | `http://object-storage:8333` (chỉ khi self-host storage; **không** ghi đè `httpHostHeader`; **không** đặt Cloudflare Access cho hostname này vì presigned URL chính là cơ chế xác thực) |
| `ssh-<env>.<domain>` | **Không** cấu hình trên tunnel của compose. Dùng một `cloudflared` cài trực tiếp trên host (service systemd, tunnel riêng hoặc cùng tunnel nhưng chạy ở host) với ingress `ssh://localhost:22` (xem bước 3) |

Container `cloudflared` trong compose truy cập `host`/`sidecar` theo tên service nên không cần `ports:`; nhưng `localhost` trong container đó là chính nó, không phải sshd của host. Vì vậy hostname SSH phải do connector chạy trên host phục vụ (`cloudflared service install <token>` với tunnel dành cho SSH). Đặt hostname vào variable `DEPLOY_SSH_HOST`.

## 3. Access cho SSH

Zero Trust → Access → Applications → Self-hosted, domain `ssh-<env>.<domain>`. Policy: **Service Auth** chỉ cho service token bên dưới.

## 4. Service token

Access → Service Auth → Create Service Token. `Client ID` → `CF_ACCESS_CLIENT_ID`, `Client Secret` → `CF_ACCESS_CLIENT_SECRET` (chỉ hiện một lần).

## 5. Bootstrap host

```bash
curl -fsSL https://get.docker.com | sh
useradd -m -s /bin/bash -G docker deploy
mkdir -p /opt/nx && chown deploy: /opt/nx
install -d -m 700 -o deploy -g deploy /home/deploy/.ssh
echo '<public key>' >> /home/deploy/.ssh/authorized_keys
```

Đặt `DEPLOY_SSH_USER=deploy`, `DEPLOY_PATH=/opt/nx`.

## 6. Kiểm tra

- Tunnel `Healthy` trong dashboard.
- `ssh -o ProxyCommand="cloudflared access ssh --hostname %h --id $CF_ACCESS_CLIENT_ID --secret $CF_ACCESS_CLIENT_SECRET" deploy@ssh-<env>.<domain>`.
- Sau deploy: `curl -fsS https://files.<domain>/healthz` trả 200.
- Sau deploy, kiểm tra IP thật của client (xem mục 7): mở WebSocket từ hai mạng khác nhau; host không còn thấy một địa chỉ duy nhất. Nếu kết nối từ nhiều người dùng vẫn bị giới hạn như một peer, kiểm tra địa chỉ container `cloudflared` có đúng `172.30.77.2` không (`docker inspect`).

## 7. IP thật của client

Toàn bộ lưu lượng công khai đi vào qua container `cloudflared`, nên nếu không cấu hình gì thì `Nx.Host` chỉ thấy một địa chỉ (của `cloudflared`) và các giới hạn theo IP của Nalix (số kết nối mỗi IP, tốc độ kết nối) áp dụng chung cho mọi người dùng.

- Compose ghim mạng dự án `nx_default` vào subnet `172.30.77.0/24` và gán `cloudflared` địa chỉ cố định `172.30.77.2`.
- `Nx.Host` chỉ tin header `CF-Connecting-IP` khi peer TCP nằm trong `NX_TRUSTED_PROXIES` (mặc định compose: `172.30.77.2/32`). Header đến từ peer khác sẽ bị từ chối ngay ở bước nâng cấp WebSocket (`RequireTrustedProxy = true`). Không chấp nhận CIDR quá rộng: prefix tối thiểu `/8` (IPv4) và `/16` (IPv6).
- Đổi địa chỉ proxy: sửa **đồng thời** `NX_TRUSTED_PROXIES` và `ipv4_address` của `cloudflared` trong `deploy/docker-compose.yml` (cùng nằm trong subnet đã ghim).
- Self-host sau proxy khác: đặt `NX_TRUSTED_PROXIES` là địa chỉ/CIDR của proxy đó và `NX_CLIENT_IP_HEADER` là `XForwardedFor` hoặc `XRealIp` (mặc định `CfConnectingIp`; `Auto` cũng được).
- Danh sách được ghi vào `nx_trusted_proxies.txt` trong thư mục cấu hình Nalix (`NALIX_CONFIG_PATH=/tmp/nx-nalix-config` trong compose) mỗi lần host khởi động; khi `NX_TRUSTED_PROXIES` rỗng file được ghi rỗng.
- **Lần deploy đầu tiên** sau thay đổi này: Docker tạo lại mạng `nx_default` vì subnet được ghim, các container khởi động lại ngắn.

## 8. Webhook Messenger

- URL callback Meta: `https://files.<domain>/webhooks/facebook`, đi qua entry sẵn có `files.<domain>` → `http://sidecar:8080`. Không thêm hostname hay ingress mới.
- **Không** áp Cloudflare Access cho `files.<domain>` tại đường dẫn `/webhooks/facebook`: Meta không qua được Access; `X-Hub-Signature-256` (và verify token ở `GET`) là cơ chế xác thực.
- Sidecar chỉ phơi ra presign, `/healthz` và `/webhooks/facebook` (theo AGENTS.md); thay đổi này không thêm route nào khác.
- Tùy chọn: thêm quy tắc Cloudflare WAF chỉ cho `GET`/`POST` trên `/webhooks/facebook` (không bắt buộc, không thể ép buộc từ repository).
- Kiểm tra (không dùng verify token thật trong lịch sử shell): `curl -fsS "https://files.<domain>/webhooks/facebook?hub.mode=subscribe&hub.verify_token=wrong&hub.challenge=1"` phải trả `403`.
