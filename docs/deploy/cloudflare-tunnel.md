# Cloudflare Tunnel

Không mở cổng inbound nào trên host. Mỗi environment có **một tunnel riêng**.

## 1. Tạo tunnel

Zero Trust → Networks → Tunnels → Create tunnel (Cloudflared) → đặt tên `nx-staging` / `nx-production`. Sao chép token → secret `CLOUDFLARE_TUNNEL_TOKEN` của environment tương ứng.

## 2. Public hostnames (ingress)

| Hostname | Service |
|:--|:--|
| `ws.<domain>` | `http://host:57300` (bật WebSockets; đổi cổng nếu đặt `NX_WS_PORT`) |
| `files.<domain>` | `http://sidecar:8080` |
| `ssh-<env>.<domain>` | `ssh://localhost:22` (xem bước 3) |

Container `cloudflared` truy cập service theo tên compose, nên không cần `ports:`. Hostname SSH trỏ tới sshd của host: chạy `cloudflared` của host hoặc dùng connector riêng cho SSH nếu sshd không nằm trong mạng compose; đặt giá trị vào variable `DEPLOY_SSH_HOST`.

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
