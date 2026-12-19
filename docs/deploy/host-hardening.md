# Bảo mật host deploy (SSH trực tiếp)

`deploy.yml` kết nối thẳng tới host bằng SSH (không qua Cloudflare Access). Mỗi environment có host, user và **khóa deploy riêng**. Các lệnh dưới đây **chạy trên console của host, giữ một phiên SSH thứ hai mở khi đổi sshd** để không tự khóa mình.

## 1. Bootstrap host

```bash
curl -fsSL https://get.docker.com | sh
useradd -m -s /bin/bash -G docker deploy
mkdir -p /opt/nx && chown deploy: /opt/nx
install -d -m 700 -o deploy -g deploy /home/deploy/.ssh
install -m 600 -o deploy -g deploy /dev/null /home/deploy/.ssh/authorized_keys
echo '<public key nx-deploy-<env>.pub>' >> /home/deploy/.ssh/authorized_keys
```

Đặt secret `DEPLOY_USER=deploy` và variable `DEPLOY_PATH=/opt/nx`.

> Thành viên nhóm `docker` tương đương root trên host. Vì vậy khóa deploy là khóa **riêng, theo từng environment, chỉ đăng nhập bằng key** và user `deploy` mặc định **không có sudo**.

## 2. sshd

Tạo `/etc/ssh/sshd_config.d/10-nx-deploy.conf`:

```text
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin no
PubkeyAuthentication yes
AuthenticationMethods publickey
AllowUsers deploy
MaxAuthTries 3
LoginGraceTime 20
```

Kiểm tra cú pháp trước khi áp dụng: `sshd -t && systemctl reload ssh`. Nếu đổi cổng (`Port <n>` trong cùng file), đặt secret `DEPLOY_PORT` và dùng dạng `[host]:port` cho `known_hosts` (workflow tự làm).

## 3. Firewall (ufw)

```bash
ufw default deny incoming
ufw default allow outgoing
ufw allow from <dải nguồn do bạn chọn> to any port <ssh port> proto tcp
ufw enable
```

Không cần mở 80/443: lưu lượng ứng dụng đi qua Cloudflare Tunnel. IP của runner GitHub-hosted là một tập rất rộng và thay đổi (`https://api.github.com/meta` → `actions`), nên danh sách cho phép chặt thường không khả thi. Các lựa chọn:

- (a) Mở cổng SSH ra ngoài, dựa vào chỉ-key + fail2ban + cổng không mặc định (đặt `Port` trong drop-in sshd, secret `DEPLOY_PORT`, dạng `known_hosts` có cổng).
- (b) Chỉ cho phép các dải `actions` đã công bố và làm mới định kỳ.
- (c) Dùng self-hosted runner với IP cố định.

## 4. fail2ban

```bash
apt-get install -y fail2ban
```

`/etc/fail2ban/jail.d/sshd.local`:

```ini
[sshd]
enabled = true
port = <ssh port>
maxretry = 3
bantime = 1h
```

Áp dụng: `systemctl restart fail2ban`.

## 5. Lấy dòng known_hosts, xoay khóa, và phạm vi của bước provision

### Lấy dòng known_hosts

Từ một máy tin cậy: `ssh-keyscan -t ed25519 -p <port> <host>`; chỉ giữ phần `ssh-ed25519 <base64>` (bỏ cột host). **Kiểm tra ngoài băng tần** trên console của server: so `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub` với `ssh-keygen -lf <(echo 'ssh-ed25519 <base64>')`; hai vân tay SHA256 phải trùng. Sau đó:

```bash
gh variable set DEPLOY_SSH_KNOWN_HOSTS --env <env> --repo ppn-systems/nx --body 'ssh-ed25519 …'
```

Đây là **Variable** (khóa công khai), không phải Secret. Workflow không bao giờ dùng `ssh-keyscan` lúc chạy hay `accept-new`.

### Xoay khóa

Lặp lại các bước trên sau khi cài lại host. `Host key verification failed` không rõ nguyên nhân có thể là tấn công MITM: điều tra trước khi đổi variable. Deploy thất bại khi host key không khớp là **tính năng**, không phải lỗi.

### Bước provision

Bước "Provision host (idempotent)" (`deploy/provision-host.sh`) chỉ cài Docker/tạo swap khi `sudo -n` chạy được. User deploy khuyến nghị **không có sudo**, nên hãy chạy các bước của `provision-host.sh` bằng tay một lần (mục 1 ở trên cùng swap 2 GiB) rồi để workflow chỉ kiểm tra.
