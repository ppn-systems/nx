# Sao lưu và khôi phục PostgreSQL

Bản dump logic của PostgreSQL (`pg_dump -Fc`) được **mã hóa trên host bằng `age`** (chỉ dùng public recipient) rồi đẩy qua HTTPS lên một bucket S3 **riêng**, có credential riêng, khác bucket media. Dịch vụ `db-backup` (image `nx-db-backup`, compose profile `backup`) chạy mỗi ngày và `remote-deploy.sh` chạy thêm một bản **trước mỗi lần deploy** (trước khi pull image và trước khi `migrate-init`).

- **Production nên có** đủ cấu hình sao lưu (khuyến nghị mạnh): bỏ trống cả bộ 5 khóa thì deploy chỉ cảnh báo (`::warning::`) và chạy không có sao lưu off-site; thiếu một phần hoặc sai thì `deploy.yml` dừng trước khi SSH (`deploy/backup/check-config.sh`) và `remote-deploy.sh` kiểm tra lại trên host.
- **Staging tùy chọn:** bật cả bộ 5 khóa bắt buộc hoặc bỏ cả bộ (không có dịch vụ `db-backup`, không có file dump nào trên host).
- Container `db-backup` chạy bằng **uid 1654, cùng uid với `host`**: `host.cert` có mode `600` và thuộc 1654, nên không uid nào khác (ngoài root) đọc được. Volume `nx_host_identity` mount `:ro` tại `/identity`; volume spool `nx_db_backup_spool` thuộc 1654 nhờ `chown` trong image. Nếu không đọc được định danh, log ghi `FAILURE tar rc=…`; bản dump và nhật ký xóa dữ liệu vẫn được tải lên.
- Release đầu tiên có `nx-db-backup` phải được build bởi `packages.yml` và deploy staging trước khi deploy production. **Không hỗ trợ rollback về tag cũ hơn release đầu tiên có `nx-db-backup`** (image `nx-db-backup:<tag cũ>` không tồn tại).

## Phạm vi và RPO/RTO

Được sao lưu:

- Cơ sở dữ liệu `nx` (toàn bộ tổ chức, một dump duy nhất): hằng ngày lúc `NX_BACKUP_AT_UTC` (mặc định 19:00 UTC = 02:00 giờ Việt Nam) và trước mỗi lần deploy.
- Volume `nx_host_identity` (định danh X25519 của host: `host.cert`, `host.public`) dưới dạng `tar` mã hóa, chỉ trong lần chạy hằng ngày. Mất khóa này thì mọi client hiện cảnh báo đổi khóa.
- **Nhật ký xóa dữ liệu** (`<prefix>erasure-journal/`): các yêu cầu xóa (thành viên, liên hệ, người gửi trong nhóm) của mọi tổ chức, kể cả yêu cầu đã nhận nhưng chưa xong hoặc thất bại; không gồm yêu cầu xuất dữ liệu và yêu cầu đang bị chặn do legal hold tại lúc ghi file (yêu cầu bị chặn **sau đó** vẫn còn trong file cũ, xem bước 7). Mỗi file chỉ chứa id yêu cầu, id tổ chức, loại, id đối tượng, provider user id của người gửi trong nhóm, id người yêu cầu và thời điểm; mã hóa `age` như dump. `db-backup` tải lên khi khởi động, mỗi 15 phút nếu có thay đổi, và trong mọi lần sao lưu. Tải lên lỗi thì ghi log, thử lại sau, không làm dừng bản dump.

**Không** được sao lưu ở đây:

- Object trong bucket media (`NX_S3_*`): bật versioning/sao chép riêng ở nhà cung cấp.
- Secret/Variable trong GitHub Environments. **Giữ bản sao của `NX_OMNI_SECRET_KEY` do chủ sở hữu quản lý: thiếu khóa này thì dữ liệu omnichannel đã mã hóa trong database khôi phục không đọc được.**
- Cấu hình Cloudflare Tunnel.

Nhật ký xóa dữ liệu có RPO khoảng 15 phút khi việc tải lên hoạt động bình thường.

Số liệu trung thực: **RPO tối đa khoảng 24 giờ** (cộng một bản trước mỗi lần deploy tại thời điểm phát hành). **RTO phụ thuộc dung lượng**; ghi lại kết quả mỗi lần diễn tập. PITR/WAL archiving là việc tiếp theo, chưa có trong v1.

## Quản lý khóa (key custody)

**Khóa riêng không bao giờ nằm trên server hay GitHub.** Server và GitHub chỉ giữ public recipient (`age1…`).

1. Trên một máy offline của chủ sở hữu: `age-keygen -o nx-backup.key`. File in ra dòng `# public key: age1…`.
2. Lưu `nx-backup.key` ở **hai nơi giữ khác nhau** (ví dụ trình quản lý mật khẩu của công ty và một bản offline cất két). Không gửi qua chat, không commit, không đặt trong `.env`.
3. Chỉ dán dòng `age1…` vào secret `NX_BACKUP_AGE_RECIPIENT`. Có thể đặt tối đa 3 recipient cách nhau bằng dấu phẩy (một recipient cho mỗi người giữ khóa): `age1aaa…,age1bbb…`. Guard từ chối giá trị bắt đầu bằng `AGE-SECRET-KEY-`.
4. **Xoay khóa:** tạo khóa mới, thêm recipient mới vào `NX_BACKUP_AGE_RECIPIENT` (giữ cả cũ), deploy; giữ khóa riêng cũ cho tới khi các bản sao lưu cũ hết hạn, rồi bỏ recipient cũ.
5. **Mất toàn bộ khóa riêng = mọi bản sao lưu không đọc được.** Không có cách khôi phục nào khác.

## Quyền truy cập (PDP)

Dump chứa dữ liệu cá nhân của mọi tổ chức. Vì vậy:

- Dump được mã hóa **trước khi rời host** và chỉ đi qua HTTPS (`http://` bị guard từ chối).
- Chỉ những vai trò được chỉ định theo nguyên tắc tối thiểu mới được đọc bucket sao lưu; ghi tên vai trò trong sổ vận hành và **rà soát quyền mỗi quý**.
- Token của host (`NX_BACKUP_S3_ACCESS_KEY`/`…_SECRET_KEY`) chỉ có quyền trên bucket sao lưu và **khác** token media. Guard so sánh bucket/access key/secret key với `NX_S3_*` và từ chối nếu trùng (không in giá trị).
- Khi khôi phục hoặc diễn tập, tạo token **chỉ đọc** dùng một lần cho bucket sao lưu, xóa sau khi xong.
- Khuyến nghị gia cố ở nhà cung cấp (chưa được tự động hóa): bật versioning hoặc object lock; không bao giờ public; token chỉ-ghi cho host cùng lifecycle rule phía bucket. Lưu ý token hiện tại của host có quyền liệt kê và xóa (cần cho việc dọn theo retention), nên host bị chiếm quyền có thể xóa bản sao lưu: đó là lý do nên bật versioning/object lock.

## Thời hạn lưu giữ và quyền xóa dữ liệu

Mặc định: **7 bản hằng ngày + 4 bản hằng tuần + 0 bản hằng tháng** (`NX_BACKUP_KEEP_MONTHLY=0`), và 3 bản trước-deploy. Cửa sổ tồn tại tối đa của một bản ghi đã xóa trong sao lưu theo mặc định khoảng **28–35 ngày** (hằng tuần giữ ~4 tuần), nằm trong giới hạn 35 ngày.

Đặt `NX_BACKUP_KEEP_MONTHLY` lớn hơn 0 là **quyết định có chủ đích của vận hành** và kéo dài cửa sổ này thêm khoảng 30 ngày mỗi bậc (6 bậc ≈ 6 tháng): chỉ làm khi đã đánh giá nghĩa vụ xóa dữ liệu theo Luật 91/2025 và Nghị định 356/2025, và ghi lại.

Dữ liệu đã xóa theo yêu cầu vẫn tồn tại trong các bản sao lưu đến khi chúng hết hạn. Vì vậy **sau mỗi lần khôi phục phải chạy lại (replay) nhật ký xóa dữ liệu trước khi cho người dùng vào hệ thống** (các bước 8–10 bên dưới).

File nhật ký được giữ ít nhất bằng bản dump cũ nhất còn trong bucket (kể cả bản hằng tháng và trước-deploy); file cũ hơn bản dump đó quá một ngày bị xóa, file mới nhất không bao giờ bị xóa. Provider user id của người gửi trong nhóm là dữ liệu cá nhân: cơ sở dữ liệu giữ nó tối đa 48 giờ sau khi xóa xong, còn trong nhật ký đã mã hóa thì nó tồn tại cùng thời hạn với các file đó (nếu lâu không deploy, bản dump trước-deploy cũ kéo dài thời hạn này).

Nhật ký chỉ được mã hóa, không được ký: ai ghi được vào bucket và biết public recipient có thể tạo file giả làm lệnh xóa khi replay. Đối chiếu số đếm của bước 9 với sổ yêu cầu xóa của tổ chức. Quy trình thông báo vi phạm dữ liệu trong 72 giờ nằm ở tài liệu tuân thủ PDP của dự án.

## Khôi phục vào máy mới

Thay `<path>` bằng `DEPLOY_PATH`. Không dán giá trị thật vào chat hoặc ticket.

1. **Chuẩn bị host:** cài Docker, tạo user `deploy` (xem `host-hardening.md`).
2. **Cấu hình:** Secrets/Variables trong GitHub Environment đã có sẵn (cùng `NX_OMNI_SECRET_KEY`!). Cập nhật `DEPLOY_HOST` và `DEPLOY_SSH_KNOWN_HOSTS` trỏ vào host mới.
3. **Chọn release:** schema của dump không được mới hơn migration của release (migration chỉ đi tới), nên dùng release đang chạy lúc tạo dump hoặc **mới hơn, không bao giờ cũ hơn**. Để tránh migration và traffic trước khi dữ liệu về, **không chạy ngay `deploy.yml` đầy đủ**: đưa `docker-compose.yml`, `postgres/runtime-role.sql` và `.env` lên host như workflow làm, rồi chỉ chạy Postgres và tạo role:
   ```bash
   cd <path>
   docker compose -f docker-compose.yml --env-file .env up -d postgres
   docker compose -f docker-compose.yml --env-file .env run --rm postgres-roles-init
   ```
4. **Lấy bản dump mới nhất và toàn bộ nhật ký xóa dữ liệu bằng token chỉ đọc** trên máy vận hành đang giữ khóa riêng. Chỉ dump được giải mã thành file; nhật ký giữ nguyên dạng mã hóa cho tới bước 9:
   ```bash
   aws --endpoint-url "$BACKUP_ENDPOINT" s3 ls "s3://$BACKUP_BUCKET/<prefix>db/scheduled/"
   aws --endpoint-url "$BACKUP_ENDPOINT" s3 cp "s3://$BACKUP_BUCKET/<prefix>db/scheduled/nx-<stamp>.dump.age" .
   aws --endpoint-url "$BACKUP_ENDPOINT" s3 cp --recursive "s3://$BACKUP_BUCKET/<prefix>erasure-journal/" erasure-journal/
   age -d -i nx-backup.key -o nx.dump nx-<stamp>.dump.age
   scp nx.dump deploy@<host>:<path>/nx.dump
   ```
5. **Khôi phục** vào database `nx` còn trống:
   ```bash
   docker compose -f docker-compose.yml --env-file .env exec -T postgres \
     pg_restore -U nx -d nx --exit-on-error --clean --if-exists < nx.dump
   ```
   Kiểm tra số dòng và migration đã ghi nhận:
   ```bash
   docker compose -f docker-compose.yml --env-file .env exec -T postgres psql -U nx -d nx -c \
     "select (select count(*) from organization) as organizations, (select count(*) from member) as members, (select count(*) from room) as rooms, (select count(*) from message) as messages, (select count(*) from schema_migrations) as migrations;"
   ```
6. **Định danh host:** tải bản `identity/scheduled/` mới nhất, giải mã trên máy vận hành, chép sang host, rồi giải nén vào volume của compose (`nx_nx_host_identity`) **trước khi** khởi động `host` (hoặc chấp nhận đổi khóa và cập nhật `ADMIN_SERVER_PUBLIC_KEY`):
   ```bash
   aws --endpoint-url "$BACKUP_ENDPOINT" s3 cp "s3://$BACKUP_BUCKET/<prefix>identity/scheduled/nx-<stamp>.tar.age" .
   age -d -i nx-backup.key -o nx-identity.tar nx-<stamp>.tar.age
   scp nx-identity.tar deploy@<host>:<path>/nx-identity.tar
   ```
   Trên host:
   ```bash
   docker run --rm -v nx_nx_host_identity:/identity -v "$PWD:/in:ro" alpine tar -xf /in/nx-identity.tar -C /identity
   ```
   `host` chạy bằng uid 1654 nên phải đọc được khóa. Đặt đúng owner và mode, rồi kiểm tra (chỉ in tên file và quyền, không in nội dung):
   ```bash
   docker run --rm -v nx_nx_host_identity:/identity alpine sh -c \
     'chown 1654:1654 /identity /identity/host.cert /identity/host.public && chmod 755 /identity && chmod 600 /identity/host.cert && chmod 644 /identity/host.public && ls -ln /identity'
   ```
   Kết quả phải là `host.cert` `-rw-------` và `host.public` `-rw-r--r--`, cả hai thuộc `1654 1654`.
7. **Legal hold:** tổ chức nào từng được đặt legal hold **sau** thời điểm của dump (kể cả hold đã gỡ) thì đặt lại **trước bước 8**, nếu không yêu cầu xóa của tổ chức đó sẽ chạy. Ghi riêng slug của những tổ chức mà hold **đã gỡ** trước sự cố: bước 11 phải gỡ lại.

   **Cảnh báo:** một yêu cầu xóa được ghi vào nhật ký khi còn đang chờ, rồi mới bị legal hold chặn, **vẫn nằm trong file nhật ký cũ** (replay đọc mọi file). Ở hệ thống cũ yêu cầu đó chưa xóa xong, và yêu cầu bị chặn không tự chạy lại. Nếu bản khôi phục không có hold, replay sẽ thực hiện việc xóa đó, **không thể đảo ngược**. Khi có hold, worker chuyển yêu cầu sang `blocked` và bước 10 liệt kê id của nó; đối chiếu với sổ yêu cầu xóa của tổ chức. Gỡ hold không làm yêu cầu `blocked` chạy lại: nếu vẫn cần xóa thì tạo yêu cầu mới, sau khi đã gỡ hold (bước 11 và 12).

   Đặt hold:
   ```bash
   docker compose -f docker-compose.yml --env-file .env exec -T postgres psql -U nx -d nx -c \
     "update organization set legal_hold = true where slug = '<slug>';"
   ```
8. **Khởi động stack không có tunnel**, để chưa ai kết nối được. Chưa chạy `deploy.yml` (nó bật tunnel). Lệnh này áp các migration mới hơn dump (`migrate-init`) rồi chạy `host`; worker trong `host` thực hiện việc xóa.:
   ```bash
   docker compose -f docker-compose.yml --env-file .env up -d host
   ```
9. **Replay nhật ký xóa dữ liệu** từ máy vận hành. Bản rõ đi thẳng qua SSH vào container, không ghi ra đĩa của host. Release dùng để khôi phục phải có lệnh `replay` (image `nx-db-backup`):
   ```bash
   (set -o pipefail
    for f in erasure-journal/*.journal.age; do age -d -i nx-backup.key "$f" || exit 1; done |
      ssh deploy@<host> 'cd <path> && docker compose -f docker-compose.yml --env-file .env run --rm --no-deps -T db-backup replay -')
   ```
   Kết quả in ra `queued` (đã xếp hàng lại), `known` (database đã biết), `absent` (đối tượng không có trong bản khôi phục), `unrepeatable` (không lặp lại được, kèm id yêu cầu). Chạy lại nhiều lần không gây tác động thêm. Với mỗi id `unrepeatable`, quản trị viên của tổ chức phải tạo lại yêu cầu xóa từ hồ sơ yêu cầu gốc.
10. **Chờ xóa xong.** Chạy lại lệnh sau cho tới khi nó thoát với mã `0`. Lệnh còn báo các yêu cầu `failed` và `blocked` (kèm id); xử lý chúng trước khi mở hệ thống:
    ```bash
    docker compose -f docker-compose.yml --env-file .env run --rm --no-deps -T db-backup check
    ```
11. **Gỡ lại hold đã gỡ trước sự cố** (chỉ sau khi bước 10 đã thoát `0`): với mỗi slug đã ghi ở bước 7, chạy lệnh sau. Hold **còn hiệu lực** thì giữ nguyên. Bỏ sót bước này, tổ chức sẽ bị hold vô thời hạn: mọi yêu cầu xóa mới đều bị chặn, việc dọn theo retention và xóa file bỏ qua tổ chức đó, và sản phẩm không hiển thị cờ này.
    ```bash
    docker compose -f docker-compose.yml --env-file .env exec -T postgres psql -U nx -d nx -c \
      "update organization set legal_hold = false where slug = '<slug>';"
    ```
12. **Mở hệ thống:** chạy `deploy.yml` đầy đủ (bật tunnel và các dịch vụ còn lại), kiểm tra `GET /healthz` và một lần đăng nhập client. Sau đó quản trị viên tổ chức tạo yêu cầu mới cho những việc xóa `blocked` vẫn còn cần (chỉ với tổ chức không còn hold). Chỉ cho người dùng vào sau bước này.
13. **Xóa an toàn** `nx.dump`, `nx-identity.tar` và bản giải mã trên máy vận hành và trên host.
14. **Ghi lại:** ngày, khóa dump đã dùng, kết quả replay, thời gian khôi phục (RTO) và người thực hiện.

### Phần không được bảo vệ

- Yêu cầu xóa được nhận **sau lần tải nhật ký cuối cùng** (thường trong 15 phút cuối; lâu hơn nếu việc tải lên đang lỗi).
- Người vận hành **không cấu hình sao lưu**: không có nhật ký nào.
- Yêu cầu xóa người gửi trong nhóm mà provider user id không kịp vào nhật ký trong 48 giờ (kể cả các yêu cầu đã hoàn thành trước khi có nhật ký): được báo là `unrepeatable`.
- Liên hệ được gộp sau thời điểm của dump rồi mới bị xóa: replay chỉ xóa liên hệ còn lại, không xóa liên hệ đã gộp vào nó.
- Tin nhắn bị thu hồi sau thời điểm của dump, và bucket media.

## Diễn tập khôi phục hằng quý

- [ ] Chọn ngẫu nhiên một dump cũ hơn 7 ngày và bản trước-deploy mới nhất.
- [ ] Khôi phục vào stack tạm `nx-drill` (các lệnh bên dưới) trên máy cách ly, không phải host production. Stack này không publish cổng nào.
- [ ] Giải mã bằng khóa riêng của người giữ khóa (chứng minh quy trình giữ khóa còn hiệu lực).
- [ ] So sánh số dòng các bảng chính với mốc trước đó.
- [ ] Chạy migration runner của ứng dụng trên bản khôi phục (`up -d host` chạy `migrate-init`).
- [ ] Trên bản khôi phục, chạy replay nhật ký xóa dữ liệu hai lần (lần hai phải `queued=0`), rồi `check` cho tới khi thoát `0`.
- [ ] Đo RTO và ghi lại.
- [ ] Đếm object theo từng loại (`db/scheduled/`, `db/predeploy/`, `identity/scheduled/`) và đối chiếu với các giá trị `NX_BACKUP_KEEP_*`.
- [ ] Xác nhận bucket sao lưu khác bucket media và guard từ chối cấu hình trùng.
- [ ] Xác nhận token sao lưu không đọc được bucket media.
- [ ] Rà soát danh sách người có quyền truy cập bucket sao lưu và token chỉ đọc đã được xóa.
- [ ] Ghi kết quả diễn tập (ngày, người thực hiện, thời lượng, sự cố) vào PR hoặc issue.
- [ ] Diễn tập thất bại là sự cố: sửa trước bản phát hành kế tiếp.

### Lệnh diễn tập

`backup.sh replay` và `check` chỉ kết nối tới host `postgres`, nên bản khôi phục được dựng bằng chính file compose, dưới **project riêng `nx-drill`** (volume và mạng riêng). Máy cách ly cần Docker, quyền pull image `ghcr.io/ppn-systems/nx-*`, và một thư mục chứa `docker-compose.yml`, `postgres/runtime-role.sql`, `nx.dump` và `erasure-journal/` (lấy như bước 4) và `nx-backup.key`. Máy này không được chạy sẵn stack `nx` (trùng subnet).

1. File môi trường chỉ dùng cho diễn tập. **Không** chép `.env` thật và không đặt `NX_BACKUP_*`, `NX_S3_*` thật: stack diễn tập không được chạm vào bucket nào. `<release>` là tag đang chạy lúc tạo dump hoặc mới hơn:
   ```bash
   cat > drill.env <<EOF
   NX_IMAGE_TAG=<release>
   POSTGRES_PASSWORD=$(openssl rand -hex 24)
   NX_DB_RUNTIME_PASSWORD=$(openssl rand -hex 24)
   CLOUDFLARE_TUNNEL_TOKEN=
   NX_S3_ACCESS_KEY=
   NX_S3_SECRET_KEY=
   NX_S3_BUCKET=
   EOF
   drill() { docker compose -p nx-drill -f docker-compose.yml --env-file drill.env "$@"; }
   ```
2. Khôi phục và đếm dòng (câu lệnh đếm như bước 5):
   ```bash
   drill up -d postgres
   drill run --rm postgres-roles-init
   drill exec -T postgres pg_restore -U nx -d nx --exit-on-error --clean --if-exists < nx.dump
   drill exec -T postgres psql -U nx -d nx -c \
     "select (select count(*) from organization) as organizations, (select count(*) from member) as members, (select count(*) from room) as rooms, (select count(*) from message) as messages, (select count(*) from schema_migrations) as migrations;"
   ```
3. Migration, `host`, replay hai lần, rồi `check` (chạy lại cho tới khi thoát `0`):
   ```bash
   drill up -d host
   replay() {
     (set -o pipefail
      for f in erasure-journal/*.journal.age; do age -d -i nx-backup.key "$f" || exit 1; done |
        drill run --rm --no-deps -T db-backup replay -)
   }
   replay
   replay
   drill run --rm --no-deps -T db-backup check
   ```
4. Dọn sạch, kể cả nhật ký xóa dữ liệu và **bản sao khóa riêng** trên máy diễn tập (khóa gốc vẫn ở hai nơi giữ). `down -v` xóa volume, nên **bắt buộc có `-p nx-drill`** (hàm `drill`); không bao giờ chạy trên stack `nx`:
   ```bash
   drill --profile backup down -v
   rm -rf drill.env nx.dump nx-backup.key erasure-journal
   ```
