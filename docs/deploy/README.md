# Triển khai Nx

## Packages

Mỗi service là một image Native AOT riêng trên GHCR (`ghcr.io/<owner>/nx-<service>`):
`nx-host`, `nx-sidecar`, `nx-connector-zalo`, `nx-connector-messenger`, `nx-fcm` và `nx-db-backup` (công cụ shell, không AOT).

## Khi nào build

Image **chỉ** được build khi publish một GitHub Release hoặc chạy tay **Release: Server images** (`images.yml`). Không build ở mỗi push/PR (CI `ci.yml` chỉ build, test, kiểm tra Native AOT publish và build head Android, không build image). App iPhone được dựng riêng: [ios.md](ios.md).

CI không chạy mọi test ở mỗi lần: một PR chỉ chạy phần mà thay đổi của nó có thể làm hỏng, một push lên `master` không chạy lại những gì PR đã chứng minh, và mỗi ngày (02:41 giờ Việt Nam) có một lần chạy toàn bộ. Test server trên Windows chỉ chạy trong lần chạy hằng ngày hoặc khi chạy tay CI. **Trước khi publish release, không được còn issue nào gắn nhãn `ci-daily` đang mở**: issue đó nghĩa là lần chạy hằng ngày đang đỏ.

Khi chạy **Release: Apps** (`packages.yml`), workflow ghi cảnh báo vào summary nếu lần chạy toàn bộ mới nhất trên `master` (hằng ngày hoặc chạy tay) bị đỏ hoặc không chứa commit được release. Nó chỉ cảnh báo, không chặn release. Chạy toàn bộ bằng tay: tab **Actions** → **CI** → **Run workflow** → nhánh `master` (hoặc `gh workflow run ci.yml --ref master`).

## Luồng triển khai

1. Publish release (draft từ Release Drafter) → `images.yml` build 6 image → tự gọi `deploy.yml` với `target: staging`.
2. Production: chạy tay `deploy.yml` (`target: production`, `version`). Environment `production` yêu cầu reviewer phê duyệt. Server riêng của một khách hàng (`target: sto`) cũng chạy tay, theo luật của production: [brand-server.md](brand-server.md). Trước khi thay đổi gì, `remote-deploy.sh` từ chối ghi đè bản cài của environment khác ([file `.environment`](brand-server.md#file-environment-trên-server), cách xóa có chủ đích ở đó). Run và trang tóm tắt ghi environment, phiên bản và khóa công khai của server.
3. `deploy.yml` SSH trực tiếp (key-only, host key đã ghim), cập nhật `.env`, `docker compose pull`, [chạy migration trong khi bản cũ vẫn phục vụ](#thứ-tự-của-một-lần-deploy), `up -d`, rồi [health gate](#health-gate). Connector chỉ chạy khi được liệt kê trong `NX_OMNICHANNEL_CONNECTORS` (`zalo`, `messenger`; mỗi connector một compose profile `connector-<tên>`); mỗi connector cần cả khóa của nó (`NX_OMNI_SECRET_KEY` cho `zalo`, `NX_PAGE_TOKEN_KEY` cho `messenger`) và tên của nó trong danh sách, có khóa mà thiếu tên thì connector không chạy và deploy in `::warning::`; Profile `push` (`fcm`) được bật khi ít nhất một provider (FCM, APNs, WNS) đủ khóa, profile `tunnel` (`cloudflared`) được bật khi có `CLOUDFLARE_TUNNEL_TOKEN`; khi tắt, container tương ứng bị dừng và xóa. Chạy `docker compose` bằng tay thì phải tự truyền `--profile tunnel` (và `--profile push`), nếu không server không truy cập được từ bên ngoài. Secret tùy chọn bị thiếu chỉ tắt tính năng của nó: xem bảng trong [secrets-and-variables.md](secrets-and-variables.md). Connector bị bỏ khỏi danh sách sẽ bị dừng và xóa ở lần deploy kế tiếp; khi rollback, lựa chọn connector được khôi phục từ `.env` trước đó.

## Health gate

`remote-deploy.sh` chấm bản release vừa lên, không chấm cả đời container: ngay trước `up -d` nó ghi lại id và restart count của từng container (khi rollback thì ghi lại lần nữa). Gate đạt khi **6 lần probe liên tiếp** đều ổn, cách nhau 5 giây; một lần hỏng thì đếm lại từ đầu. Tối đa 30 lần probe.

Mỗi lần probe:

- mọi service (trừ `*-init`) có container `running`, không restart kể từ lúc deploy (container mới đếm từ 0), và `healthy` nếu có health check;
- `GET http://sidecar:8080/healthz` trả lời;
- cổng của host (`NX_WS_PORT`, mặc định `57300`) nhận kết nối TCP. Chỉ mở rồi đóng, không gửi request, nên host không ghi log.

Khi gate hỏng, output nêu từng service và lý do (state, số lần restart kể từ deploy, health, hoặc probe nào không trả lời), không in giá trị nào của `.env`. Service của Nx bị restart còn được in 200 dòng log đầu tiên kể từ lúc deploy, để đọc được lỗi của lần khởi động đầu; service của bên thứ ba (`postgres`, `cloudflared`…) chỉ được nêu tên kèm lệnh `docker logs` để xem trên server.

Gate **không** thấy lỗi xảy ra sau cửa sổ của nó (host chết sau khi đã đạt 6 lần), và không thử đăng nhập hay gửi tin qua `/ws/`. Chỉnh bằng biến môi trường của `remote-deploy.sh`: `NX_GATE_ROW` (6), `NX_GATE_INTERVAL` (5 giây), `NX_GATE_ATTEMPTS` (30).

## Sao lưu

`db-backup` (compose profile `backup`) tạo dump PostgreSQL mã hóa bằng `age` mỗi ngày và `remote-deploy.sh` chạy thêm một bản trước mỗi lần deploy, đẩy lên bucket S3 riêng (khác bucket media). **Production từ chối deploy nếu thiếu cấu hình sao lưu**; staging tùy chọn. Release đầu tiên chứa `nx-db-backup` phải được deploy staging trước production, và không thể rollback về tag cũ hơn. `db-backup` chạy bằng uid 1654, cùng uid với `host`, để đọc được `host.cert` (mode `600`) trong volume định danh mount `:ro`. Chi tiết, quản lý khóa, khôi phục và diễn tập hằng quý: [restore.md](restore.md). Các khóa `NX_BACKUP_*`: [secrets-and-variables.md](secrets-and-variables.md).

## Sự cố và thông báo vi phạm dữ liệu

Quy trình xử lý sự cố, xác định phạm vi theo tổ chức bằng nhật ký hoạt động và mẫu thông báo trong 72 giờ: [breach-notification-runbook.md](breach-notification-runbook.md).

## Kho S3 phải hỗ trợ gì

Cloudflare R2 và SeaweedFS 4.58 (bản trong `deploy/`) đáp ứng đủ. Tệp của hồ sơ nhân viên (bản chụp CCCD, hợp đồng, giấy khám sức khỏe) chỉ được nhận khi người vận hành khai `NX_STORAGE_ENCRYPTED_AT_REST=true`: R2 tự mã hóa nên đặt `true`; Nx không kiểm tra lời khai. Kho S3 khác phải có:

- URL ký sẵn (Signature V4) cho `PUT`, `GET`, `HEAD`, `DELETE`, và ghi đè `response-content-type`, `response-content-disposition` khi `GET`.
- **Ghi có điều kiện `If-None-Match: *` trên `PUT`**: khóa đã tồn tại thì trả `412`, kể cả khi hai `PUT` đến cùng lúc. Link tải lên chỉ ghi được một lần nhờ header này (header nằm trong chữ ký, nên `PUT` thiếu nó bị từ chối). Amazon S3 và Cloudflare R2 công bố hỗ trợ; SeaweedFS 4.58 được đo trong test tương thích S3. Kho bỏ qua header thì người tải lên thay được file đã gửi trong thời hạn của link: không dùng kho đó. Không có thiết lập nào tắt điều kiện này.
- Mọi proxy đứng trước kho phải chuyển nguyên `Content-Type`, `Content-Length` và `If-None-Match`.

`host`, `sidecar` và ứng dụng phải cùng bản: ứng dụng hoặc `host` cũ không gửi `If-None-Match` nên tải lên (và xuất dữ liệu) bị từ chối.

## Self-host object storage (SeaweedFS)

SaaS dùng Cloudflare R2 (không cần gì thêm, trừ khi cổng quản trị chuyển logo, tệp của hồ sơ nhân viên hoặc hiện ảnh đại diện: khi đó phải đặt CORS trên bucket, xem `admin-portal.md`). Self-host một node: đặt `NX_SELF_HOST_STORAGE=true` trong `.env` trên host (hoặc variable cùng tên) để `remote-deploy.sh` bật compose profile `self-host-storage`, chạy `object-storage` (SeaweedFS, không publish cổng) và `object-storage-init` (tạo bucket private `NX_S3_BUCKET`, idempotent).

- `NX_S3_ENDPOINT=http://object-storage:8333`, `NX_S3_PUBLIC_ENDPOINT=https://files-<env>.<domain>`, `NX_S3_REGION=us-east-1`, `NX_S3_FORCE_PATH_STYLE=true`.
- Để trống `NX_STORAGE_ENCRYPTED_AT_REST`: SeaweedFS trong `deploy/` ghi dữ liệu không mã hóa, nên không tải được tệp vào hồ sơ nhân viên. Chỉ đặt `true` khi người vận hành đã tự bảo đảm đĩa hoặc kho mã hóa dữ liệu lưu; đổi giá trị không làm gì với tệp đã lưu.
- `NX_S3_ACCESS_KEY` / `NX_S3_SECRET_KEY` là identity S3 của SeaweedFS (file cấu hình được sinh trong tmpfs lúc khởi động).
- Ingress `files-<env>.<domain>` → `http://object-storage:8333`: xem `cloudflare-tunnel.md`.
- Dữ liệu object storage cũ (nếu có): sao chép bằng bất kỳ công cụ S3 sync nào.
- Variable `NX_SELF_HOST_STORAGE` đã được `deploy.yml` chuyển tiếp vào `.env` trên host.
- `deploy.yml` tải `seaweedfs/entrypoint.sh` lên host. Nếu một lần deploy cũ để Docker tạo thư mục trùng tên (thuộc `root`), xóa thư mục `<DEPLOY_PATH>/seaweedfs` bằng quyền `root` rồi deploy lại.

## Dev stack (chỉ để phát triển)

- `deploy/docker-compose.yml` là stack production/staging — không chạy ở máy local.
- `deploy/docker-compose.dev.yml` chỉ dành cho phát triển (PostgreSQL + SeaweedFS với thông tin đăng nhập tạm): `docker compose -f deploy/docker-compose.dev.yml up -d` (chạy từ thư mục gốc repo).

## Vai trò cơ sở dữ liệu

- Owner `nx` (superuser, mật khẩu `POSTGRES_PASSWORD`) chỉ được dùng bởi `postgres`, `postgres-roles-init` và `migrate-init`. Migration phải chạy bằng owner vì baseline tạo extension, role `nx_app` và bảng (`CREATE EXTENSION`/`CREATE ROLE` cần quyền cao); migration không được chứa DML trên bảng `FORCE ROW LEVEL SECURITY`.
- Role `nx_runtime` (không superuser, không `BYPASSRLS`, mật khẩu `NX_DB_RUNTIME_PASSWORD`) được dùng bởi `host`, `sidecar`, `connector-zalo`, `connector-messenger` và `fcm`; row-level security chỉ có hiệu lực với role này.
- Tạo secret: `openssl rand -base64 32 | tr -d '/+=\n'` (không chứa `;`, `=` hoặc dấu nháy vì được ghép vào connection string).
- Thứ tự khởi động: `postgres` → `postgres-roles-init` → `migrate-init` → `host` / satellites.
- Nếu `NX_ENVIRONMENT` khác `Development` và role là superuser/`BYPASSRLS`, `host`, `connector-zalo`, `connector-messenger` và `fcm` từ chối chạy (mã thoát 78, log `Critical` chỉ chứa tên role); `sidecar` không thoát mà chỉ để webhook Messenger tắt (presign và `/healthz` vẫn chạy). Development (`docker-compose.dev.yml`) vẫn dùng superuser `nx` và chỉ cảnh báo.
- Kiểm tra thủ công: `docker compose exec postgres psql -U nx -d nx -c "select rolname, rolsuper, rolbypassrls from pg_roles where rolname in ('nx','nx_runtime')"`.

## Thứ tự của một lần deploy

1. Sao lưu, rồi `docker compose pull`.
2. Bật `postgres` (không tạo lại nếu đang chạy), chạy `postgres-roles-init` rồi `migrate-init` của bản mới đến khi xong. `host` và các satellite cũ vẫn phục vụ.
3. Chỉ khi bước 2 thành công mới `up -d` để thay container.

Server còn dữ liệu trên PostgreSQL 17 được chuyển sang 18 giữa bước 2 và bước 3 của một lần deploy, có vài phút ngừng phục vụ: [postgres-18.md](postgres-18.md).

Nếu bước 1 (pull) hoặc bước 2 hỏng, nhường khóa hết hạn hay quá thời gian, lần deploy kết thúc bằng lỗi: không container cũ nào bị thay, không có rollback container, `.env` ghi lại phiên bản đang chạy, và output có 50 dòng log cuối của service hỏng. `host` cũ vẫn chạy bản cũ (output chỉ nói server còn chạy khi thấy container `host` đang chạy); các script đã áp dụng xong trước script hỏng vẫn giữ nguyên, nên mỗi migration phải chạy được với bản release trước. Một migration viết lại cả bảng vẫn giữ khóa bảng đó trong lúc viết, và host cũ phải chờ.

Mật khẩu runtime mới (`NX_DB_RUNTIME_PASSWORD`): trong lúc migration, role vẫn giữ mật khẩu cũ (lấy từ `.env.previous`) để container cũ mở được kết nối mới; `up -d` mới đặt mật khẩu mới.

Mất kết nối SSH (hoặc job bị ngắt) trong lúc migration: script kết thúc ở dòng output kế tiếp, `.env` được trả về phiên bản cũ, container cũ vẫn chạy, nhưng container `migrate-init` có thể còn chạy tiếp. Lần deploy sau dừng và thay container đó (`--force-recreate`): script đang dở được rollback rồi chạy lại. Nếu bản sao lưu trước deploy phải chờ khóa của migration còn chạy và quá 600 giây, lần deploy đó dừng mà chưa thay đổi gì; hãy chạy lại, hoặc `docker compose stop migrate-init` trước.

## Migration cơ sở dữ liệu

- Schema khởi đầu là `0001_baseline.sql`; các migration tiếp theo nằm trong `server/Nx.Infrastructure/Migrations/Scripts/` (`0002`–`0028` tính đến hiện tại — luôn kiểm tra thư mục này để chọn số kế tiếp).
- Baseline và mọi script đã ghi nhận không bao giờ được sửa (runner so checksum Keccak-256 và từ chối script đã đổi).
- Nếu database có lịch sử migration cũ không khớp `0001_baseline.sql`, `migrate-init` thoát mã `1` với `LegacyMigrationHistoryException` mà không sửa dữ liệu.
- Migration chỉ chờ mỗi khóa vài giây rồi nhường và thử lại, để host đang chạy không bị kẹt phía sau. Nếu sau 10 phút (tính cho cả lần chạy, từ lần bị từ chối đầu tiên) vẫn không lấy được khóa (ví dụ còn một bản backup, một truy vấn dài hay một transaction bị bỏ mở), `migrate-init` thoát mã `1` với dòng log `Migration gave up waiting for a lock … (Script=…, WaitedFor=<bảng>, …)`: script đó chưa thay đổi gì, hãy chờ hoặc kết thúc phiên đang giữ khóa rồi chạy deploy lại.

## Khóa định danh của host

- Volume `nx_host_identity` mount tại `/var/lib/nx/identity`; `NX_CERT_PATH=/var/lib/nx/identity/host.cert` (khóa riêng) và `host.public` (khóa công khai). Ngoài Development, `Nx.Host` bắt buộc `NX_CERT_PATH` là đường dẫn tuyệt đối.
- `host.cert` phải thuộc `1654:1654` với mode `600` (`host.public`: `644`), nếu không `host` và `db-backup` không đọc được. Sau khi khôi phục thủ công, làm theo bước 6 của [restore.md](restore.md).
- Không bao giờ chạy `docker compose down -v` trên stack `nx`.
- Sao lưu: `docker run --rm -v nx_nx_host_identity:/src:ro -v "$PWD":/out alpine tar -C /src -czf /out/nx-host-identity.tgz .` rồi mã hóa trước khi lưu.
- Mất khóa = mọi client phải tin cậy lại và phải cập nhật `ADMIN_SERVER_PUBLIC_KEY` (nếu có ghim sẵn).
- `remote-deploy.sh` giới hạn migration và `compose up` cộng lại ở 900 giây (migration được tối đa 7/8, tức 788 giây; `up` được phần còn lại) và báo lỗi rõ ràng thay vì treo; job `deploy.yml` có giới hạn 50 phút. Khi migration hết giới hạn, script dừng container `migrate-init`: migration đang chạy bị hủy và transaction của nó được rollback, các script đã xong trước đó vẫn giữ nguyên, và container cũ không bị đụng tới. Khi `up` hết giới hạn, script dừng `migrate-init` rồi mới rollback; nếu trong 60 giây không dừng được thì không rollback. Script in 50 dòng cuối của log `migrate-init` vào output của lần deploy (dòng log đó nêu tên script đang chạy hoặc đang lỗi).
- `NX_DEPLOY_UP_TIMEOUT` (giây) chỉ đặt được trong shell trên server khi chạy `remote-deploy.sh` bằng tay. `deploy.yml` không truyền biến này (đặt trong GitHub environment không có tác dụng) và script không đọc nó từ `.env`. Dùng khi một migration cần hơn 788 giây (7/8 của giới hạn): trong thư mục deploy (đã có file của đúng phiên bản do lần deploy trước tải lên), tạo lại hai file mà mỗi lần chạy đều xóa (lần deploy lỗi đã khôi phục `.env` cũ: nếu bản mới cần biến cấu hình mới thì thêm cả chúng vào `.env.fragment`), rồi chạy. Đọc token trước bằng lệnh sau, chạy riêng một mình (token không hiện ra và không vào lịch sử shell):

  ```bash
  read -rs GHCR_TOKEN   # token có quyền read:packages
  ```

  Sau đó:

  ```bash
  umask 077
  printf 'NX_IMAGE_TAG=<version>\n' > .env.fragment
  printf 'GHCR_USER=<user>\nGHCR_TOKEN=%s\n' "$GHCR_TOKEN" > .ghcr-login
  unset GHCR_TOKEN
  NX_DEPLOY_UP_TIMEOUT=3600 bash remote-deploy.sh "$PWD" <version> <staging|production> <environment>
  ```

## Rollback

- Tự động: nếu health gate thất bại, `deploy/remote-deploy.sh` khôi phục `.env.previous` (tag cũ) và job báo lỗi.
- Thủ công: chạy `deploy.yml` với `version` cũ.
- **Khi đã có tệp trong hồ sơ nhân viên, không chạy image cũ hơn bản đưa vào tính năng này.** Bản cũ không biết loại tệp đó (purpose 8): các yêu cầu file chung của nó trao tệp cho bất kỳ thành viên nào biết id, không cần quyền và không ghi audit, và việc xóa hồ sơ của nó thất bại vì dòng tệp còn đó.

## Thiết lập lần đầu

- `brand-server.md` — server riêng cho một thương hiệu, từng bước.
- `cloudflare-tunnel.md` — tunnel và hostname cho lưu lượng ứng dụng.
- `host-hardening.md` — bootstrap host, sshd key-only, firewall, fail2ban, dòng `known_hosts`.
- `secrets-and-variables.md` — toàn bộ secret/variable.
- `messenger-webhook.md` — bật webhook Messenger và connector Messenger.
- Tạo environment và nhập giá trị:

```bash
scripts/gh-bootstrap-environments.sh --env both            # hỏi từng giá trị (secret ẩn)
scripts/gh-bootstrap-environments.sh --env staging --only-required
scripts/gh-bootstrap-environments.sh --env sto             # một environment bất kỳ
scripts/gh-bootstrap-environments.sh --list                # chỉ in tên
```

Script yêu cầu `gh` đã đăng nhập; bỏ trống = bỏ qua; không bao giờ in giá trị.

Chi tiết release/image: `packages.md`. App iPhone (workflow **iOS app**, chỉ chạy trong simulator): [ios.md](ios.md). Push (FCM/APNs/WNS): `push-providers.md`. Cổng quản trị (Cloudflare Pages, `deploy-admin.yml`): `admin-portal.md`.

## PostgreSQL: prepared statements và connection pooler

- `Nx.Host` và các satellite tự động chuẩn bị (prepare) câu lệnh SQL lặp lại: `Max Auto Prepare=64`, `Auto Prepare Min Usages=5`.
- Compose đi kèm kết nối thẳng tới PostgreSQL, nên không cần thay đổi gì.
- Nếu đặt PgBouncer hoặc pooler khác ở chế độ transaction phía trước PostgreSQL: đặt `NX_POSTGRES_MAX_AUTO_PREPARE=0` cho `Nx.Host`, và thêm `;Max Auto Prepare=0` vào `NX_POSTGRES_CONNECTION_STRING` của các satellite. Biến tùy chọn `NX_POSTGRES_AUTO_PREPARE_MIN_USAGES` (2..1000) chỉnh ngưỡng prepare cho `Nx.Host`.
- Khóa viết trong connection string luôn thắng biến môi trường.
- Khi còn auto-prepare, kết nối khởi động với `Options=-c jit=off` (bật JIT thì một số truy vấn ngắn chậm gấp nhiều lần), trừ khi `Options` đã nêu `jit`. `Max Auto Prepare=0` không thêm tùy chọn nào vì pooler có thể từ chối; khi đó đặt trên PostgreSQL: `ALTER ROLE <role của Nx> SET jit = off;`.
- Sau khi chạy migration schema, khởi động lại các satellite cùng với host để plan đã cache được tạo lại.
