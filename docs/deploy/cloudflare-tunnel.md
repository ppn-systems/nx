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
