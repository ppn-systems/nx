# Webhook Messenger và connector Messenger

Mặc định mọi giá trị dưới đây để trống: route webhook không tồn tại và không có connector nào chạy (bỏ connector khỏi `NX_OMNICHANNEL_CONNECTORS` thì container của nó bị dừng và xóa ở lần deploy kế tiếp).

## Giá trị cần đặt (theo từng GitHub Environment)

| Tên | Loại | Ghi chú |
|:--|:--|:--|
| `FACEBOOK_APP_SECRET` | Secret | Meta for Developers → App settings → Basic. Phải đặt cùng `FACEBOOK_VERIFY_TOKEN`. |
| `FACEBOOK_VERIFY_TOKEN` | Secret | Tạo bằng `openssl rand -hex 16`. |
| `FACEBOOK_APP_SECRET_PREVIOUS` | Secret (tùy chọn) | Bí mật cũ, chỉ trong lúc xoay vòng. |
| `NX_PAGE_TOKEN_KEY` | Secret | Tạo bằng `openssl rand -base64 32`. Bắt buộc khi `NX_OMNICHANNEL_CONNECTORS` có `messenger`; khác `NX_OMNI_SECRET_KEY`. |
| `NX_OMNICHANNEL_CONNECTORS` | Variable | `messenger` (hoặc `zalo,messenger`). |

## Bật

1. Đặt các giá trị trên, rồi chạy lại `deploy.yml`. Bước `Validate omnichannel configuration` chỉ in tên biến, không bao giờ in giá trị.
2. Trong Meta: Callback URL `https://files.<domain>/webhooks/facebook`, Verify token = `FACEBOOK_VERIFY_TOKEN`, đăng ký hai trường `messages` và `message_echoes`, cho cả webhook của app lẫn đăng ký (subscription) của Page. `message_echoes` đưa tin trả lời gõ trong hộp thư của Page (Meta Business Suite) vào hội thoại; tin cũ không được tải về.
3. Page được kết nối bởi admin của tổ chức qua luồng `ConnectAccessTokenAccount` (token được mã hóa trong cơ sở dữ liệu), không phải bằng secret của deploy. Để đổi token hoặc gỡ một Page, admin kết nối lại hoặc ngắt kết nối Page đó.
   Sau khi kết nối, người vận hành gửi thử một tin trả lời từ Business Suite và kiểm tra tin đó hiện trong Nx; đồng thời kiểm tra rằng tin trả lời tức thì hoặc tin báo vắng mặt **không** hiện. Nếu có hiện, hãy tắt tính năng đó trong Meta, vì Nx sẽ tính nó là đã trả lời khách.
4. Xoay vòng app secret: đặt giá trị cũ vào `FACEBOOK_APP_SECRET_PREVIOUS`, giá trị mới vào `FACEBOOK_APP_SECRET`, deploy; sau khi Meta đã chuyển sang secret mới thì xóa `FACEBOOK_APP_SECRET_PREVIOUS`.
5. Tắt connector: bỏ `messenger` khỏi `NX_OMNICHANNEL_CONNECTORS` rồi chạy lại deploy; container `connector-messenger` bị dừng và xóa (dữ liệu inbox/outbox trong PostgreSQL được giữ).

## Attachments

- `connector-messenger` tải ảnh/video/audio/file khách gửi (URL CDN của Meta hết hạn nhanh) về bucket private `NX_S3_*` (cùng bucket và credential với `sidecar`), rồi ghi lại payload dòng inbox ở phiên bản 2 chỉ còn id đối tượng, không còn URL. `host` không bao giờ tải media của nhà cung cấp.
- Chỉ attachment đầu tiên của mỗi tin được tải (tối đa 25 MB). Loại được kiểm tra bằng nội dung thực của file, không tin khai báo của Meta; `file` luôn tải về dạng download, không hiển thị inline.
- `host` giữ dòng inbox chưa xử lý tối đa 10 phút để connector kịp tải. Nếu connector tắt, lỗi vĩnh viễn hoặc hết 5 lần thử (15, 30, 60, 120 giây), tin nhắn vẫn được giao với nội dung thay thế (`[image]`...) và không URL nào được giữ lại.
- Chỉ tải từ host có hậu tố `fbcdn.net` và `fbsbx.com` (đổi bằng `NX_MESSENGER_MEDIA_HOST_SUFFIXES`); giới hạn tuỳ chọn: `NX_MESSENGER_MEDIA_MAX_BYTES`, `NX_MESSENGER_MEDIA_TIMEOUT_SECONDS`, `NX_MESSENGER_MEDIA_CONCURRENCY`. Không đặt `NX_S3_BUCKET` thì attachment chỉ hiện nội dung thay thế (connector ghi cảnh báo `NX_S3_BUCKET is not set` khi khởi động).

## Bảo mật

- `sidecar` và `connector-messenger` dùng role `nx_runtime` (không superuser, không `BYPASSRLS`); role đặc quyền khiến webhook tắt / connector từ chối chạy.
- Token Page được lưu mã hóa trong `omni_channel_account.session_material_encrypted`; chỉ `host` và `connector-messenger` nhận `NX_PAGE_TOKEN_KEY` (không phải `sidecar`, không phải `connector-zalo`). Secret cũ `NX_MESSENGER_PAGE_TOKENS` không còn được đọc: hãy xóa nó khỏi GitHub Environment nếu còn tồn tại.
- Không có biến môi trường nào thay thế token trong cơ sở dữ liệu; Page chưa kết nối hoặc thiếu `NX_PAGE_TOKEN_KEY` thì gửi thất bại với `page_token_missing` / `page_token_unreadable`.
- Không có giá trị nào được ghi log. Callback URL và việc không áp Access: xem `cloudflare-tunnel.md` mục 5.
