# Chuyển PostgreSQL 17 sang 18

Server đã chạy Nx trên PostgreSQL 17 được chuyển sang 18 **một lần**, trong một lần deploy bình thường. Không cần lệnh nào thêm. Server cài mới dùng thẳng 18.

**Lần deploy đó làm Nx ngừng phục vụ vài phút.** Nên chạy trên staging (hoặc server ít quan trọng nhất) trước, rồi mới đến các server còn lại, vào giờ vắng.

Dữ liệu của 17 nằm ở volume `nx_postgres_data` và **được giữ nguyên**. Dữ liệu của 18 nằm ở volume mới `nx_postgres_18`. PostgreSQL 17 chỉ bị đọc; việc chuyển đổi là đổi tên một file trong volume cũ, nên 17 và 18 không bao giờ cùng phục vụ.

## Bạn thấy gì khi deploy

1. Sao lưu và chạy migration như mọi lần, trên 17.
2. `PostgreSQL 17 to 18: rehearsal; the running version keeps serving.` Chạy thử: sao chép toàn bộ database sang 18 rồi xóa bản sao. Nx vẫn phục vụ.
3. `... Stopping the services now: Nx is down until PostgreSQL 18 holds the data`. Từ đây Nx ngừng. Script dừng `host`, `sidecar`, connector, `fcm`, `db-backup`, sao chép lại, so sánh 17 với 18, rồi bật 18.
4. `PostgreSQL 18 is running.` Sau đó thay container và qua health gate như thường lệ.

Trong lúc Nx ngừng, output được ghi vào `<DEPLOY_PATH>/postgres-upgrade.log` và được in lại sau. Tệp này được xóa khi lần deploy kết thúc; nếu mất kết nối giữa chừng, nó được giữ lại để bạn đọc và lần deploy sau xóa. Mất kết nối SSH giữa chừng không làm Nx ngừng mãi: script tự làm tiếp hoặc tự quay về 17 trên server. Nếu server khởi động lại hoặc script bị giết giữa chừng, **chạy lại deploy**: dịch vụ được bật lại trước tiên.

## Mất bao lâu

Đo trên máy 16 nhân nhanh: khoảng **1 phút cho mỗi GB** dữ liệu. VPS nhỏ có thể chậm hơn 2 đến 4 lần. Cộng thêm 30 đến 90 giây để dừng và bật lại. Lần chạy thử mất chừng đó thời gian nữa nhưng Nx không ngừng. Output của lần chạy thử ghi số giây thật của server.

Cần thêm đĩa trống: khoảng 1,5 lần kích thước database cộng 2 GB.

Mỗi lần sao chép có giới hạn 1800 giây. Nếu lần chạy thử dùng quá 2/3 giới hạn, server ở lại 17 và output ghi giá trị cần đặt cho variable `NX_POSTGRES_COPY_TIMEOUT` (xem [secrets-and-variables.md](secrets-and-variables.md)). Với giá trị lớn hơn 1800, job GitHub (120 phút) có thể hết giờ trước; server vẫn tự làm nốt.

## Khi server từ chối chuyển

Nếu lần chạy thử không đạt, **chưa có gì bị dừng**: deploy vẫn hoàn tất trên 17, và dòng cuối của output cùng trang tóm tắt của workflow ghi `this server is STILL ON PostgreSQL 17`, lý do và việc cần làm. Sửa rồi deploy lại.

| Lý do | Cách xử lý |
|:--|:--|
| `two names are equal under the rules of PostgreSQL 18` | Hai thẻ, pipeline hoặc bước có tên mà 18 coi là trùng. Đổi tên một trong hai trong ứng dụng |
| `not enough disk` | Giải phóng đĩa đến mức output nêu |
| `took ... s, too close to the limit` | Đặt `NX_POSTGRES_COPY_TIMEOUT` ít nhất bằng số output nêu |
| `the backup image ... has no pg_dump 18` | Deploy một phiên bản phát hành từ khi có PostgreSQL 18 |
| `settings that the copy would not carry over` | Ai đó đã đặt `ALTER DATABASE`, `ALTER SYSTEM` hoặc `GRANT`/`REVOKE ON DATABASE` bằng tay. Hoàn tác trên 17 (`ALTER DATABASE nx RESET <tên>`, `ALTER SYSTEM RESET <tên>` rồi khởi động lại `postgres`) |
| `the server also holds other databases` | Chuyển hoặc xóa database không phải của Nx |
| `The copy failed; its messages are above.` | Đọc các dòng lỗi phía trên; báo cho đội phát triển. Lỗi chỉ in dòng đầu, không in dữ liệu |

Nếu lỗi xảy ra **sau khi** đã dừng dịch vụ (sao chép, so sánh, chuyển hoặc bật 18), script quay về 17, bật lại đúng các container cũ, và lần deploy kết thúc bằng lỗi. Nếu cả việc quay về cũng lỗi (`Going back to PostgreSQL 17 failed`), dữ liệu 17 vẫn đủ: chạy lại deploy.

`The PostgreSQL volumes hold no database that can be used safely (state ...)`: script không đổi gì. `conflict` nghĩa là 18 đã phục vụ mà volume cũ lại có một database 17 (ai đó đã chạy file compose cũ trên volume rỗng); `lost` và `damaged` nghĩa là thiếu file. Đừng xóa volume nào; báo cho đội phát triển.

## Sau khi chuyển

- Dữ liệu 17 cũ còn nguyên và **chứa dữ liệu cá nhân**. Khi đã chắc chắn (vài ngày), xóa nó, và **luôn xóa trước ngày thứ 35**. Sau 14 ngày mỗi lần deploy đều nhắc. Trên server, trong `DEPLOY_PATH`:
  ```bash
  docker compose -f docker-compose.yml --env-file .env run --rm --no-deps postgres-upgrade-init drop-old
  ```
- Deploy một phiên bản Nx cũ hơn thay đổi này: image `db-backup` cũ chỉ có `pg_dump` 17, nên khi sao lưu đang bật, lần deploy dừng ở bước sao lưu. Nếu rollback tự động đưa bản cũ lên, output cảnh báo `there is NO DAILY BACKUP` cho đến lần deploy thành công kế tiếp.

## Quay về 17 bằng tay, sau khi 18 đã phục vụ

Luôn lấy một bản dump của 18 trước:

```bash
cd <DEPLOY_PATH>
docker compose -f docker-compose.yml --env-file .env exec -T postgres pg_dump -U nx -d nx -Fc > nx-18.dump
```

File này chưa mã hóa và chứa dữ liệu cá nhân: giữ trên server, xóa khi xong.

**a) Chấp nhận mất dữ liệu ghi từ lúc chuyển.** Đặt `P` là các profile server đang dùng (ví dụ `--profile tunnel --profile backup --profile connector-zalo`):

```bash
C="docker compose -f docker-compose.yml --env-file .env"
$C $P stop
$C run --rm --no-deps postgres-upgrade-init back
$C -f docker-compose.postgres17.yml $P up -d
```

Lệnh `up -d` phải đầy đủ (không có `--no-deps`) để `postgres-roles-init` đặt lại mật khẩu của `nx_runtime`. Dữ liệu 18 được đổi tên sang `18.aside-<thời điểm>` trong volume mới, không bị xóa; xóa bằng `... run --rm --no-deps postgres-upgrade-init drop-aside`. **Lần deploy kế tiếp sẽ lại chuyển sang 18.**

**b) Giữ dữ liệu đã ghi.** Phải dump 18 rồi khôi phục vào 17. PostgreSQL không bảo đảm chiều này và tài liệu này chưa thử các lệnh đó: giữ nguyên hiện trạng và báo cho đội phát triển.

## Self-host: chuyển bằng tay

Lấy các file mới (`docker-compose.yml`, `docker-compose.postgres17.yml`, `postgres/upgrade.sh`) nhưng **chưa chạy `up`**, 17 vẫn đang chạy. Đặt `C` và `P` như trên.

```bash
$C $P pull                                                       # 1. tải image; tự lấy một bản sao lưu
$C run --rm --no-deps postgres-upgrade-init copy rehearsal       # 2. chạy thử, Nx vẫn phục vụ
$C $P stop host sidecar connector-zalo connector-messenger fcm db-backup   # 3. dừng mọi dịch vụ trừ postgres
$C run --rm --no-deps postgres-upgrade-init copy                 # 4. sao chép và so sánh
$C stop -t 120 postgres && $C run --rm --no-deps postgres-upgrade-init commit   # 5. chuyển (trong 15 phút sau bước 4)
$C $P up -d                                                      # 6. chạy trên 18
```

Ở bước 3 chỉ nêu các dịch vụ server có chạy. Lỗi trước bước 5: bật lại các dịch vụ đã dừng (`$C $P start`).

Lỡ chạy `up` quá sớm: `postgres` từ chối khởi động (xem `$C logs postgres`), không có database rỗng nào được tạo. Để chạy lại 17, thêm `-f docker-compose.postgres17.yml` sau `-f docker-compose.yml`. Cách này cũng dùng cho server được deploy tự động sau một lần từ chối, vì file compose mới đã nằm trên server.
