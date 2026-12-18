# Push providers (Nx.FCM)

`Nx.FCM` là satellite gửi push: đọc `notification_outbox` từ PostgreSQL (`LISTEN/NOTIFY` kênh `nx_push` + quét lại mỗi 15 giây) rồi gửi qua **FCM** (Android/iOS), **APNs** (macOS) và **WNS** (Windows). Satellite chỉ gọi HTTPS ra ngoài, không mở cổng nào.

**Quyền riêng tư:** payload chỉ gồm id (`v`, `kind`, `org`, `room`, `seq`, `reason`) và chuỗi cố định theo `locale` (ví dụ `"Bạn có tin nhắn mới"`). Không bao giờ có nội dung tin nhắn, tên file, tên phòng hay dữ liệu liên hệ. Log chỉ ghi id, provider, mã HTTP và *fingerprint* token (8 ký tự hex đầu của SHA-256), không ghi token hay khóa.

Mỗi provider là tùy chọn: thiếu cấu hình thì provider đó bị tắt. Job mà mọi thiết bị đều thuộc provider đã tắt sẽ được đánh dấu `no_device` với `last_error = provider_disabled`. Bật service bằng compose profile `push` (`docker compose --profile push up -d`).

## Tên cấu hình

GitHub secret/variable → biến môi trường trong container (compose ánh xạ sẵn):

| GitHub | Container (`NX_*`) | Loại |
|:--|:--|:--|
| `FCM_PROJECT_ID` | `NX_FCM_PROJECT_ID` | Variable |
| `FCM_SERVICE_ACCOUNT_JSON_B64` | `NX_FCM_SERVICE_ACCOUNT_JSON_B64` | Secret |
| `APNS_AUTH_KEY_P8_B64` | `NX_APNS_KEY_P8_B64` | Secret |
| `APNS_KEY_ID` | `NX_APNS_KEY_ID` | Variable |
| `APNS_TEAM_ID` | `NX_APNS_TEAM_ID` | Variable |
| `APNS_BUNDLE_ID` | `NX_APNS_BUNDLE_ID` | Variable |
| `APNS_USE_SANDBOX` | `NX_APNS_USE_SANDBOX` | Variable |
| `WNS_CLIENT_ID` | `NX_WNS_CLIENT_ID` | Variable |
| `WNS_CLIENT_SECRET` | `NX_WNS_CLIENT_SECRET` | Secret |

## FCM (Android/iOS, HTTP v1)

1. Firebase console → Project settings → General: lấy **Project ID** → `FCM_PROJECT_ID`.
2. Project settings → Service accounts → *Generate new private key* (JSON). Mã hóa thành một dòng:

   ```bash
   base64 -w0 service-account.json   # macOS: base64 -i service-account.json | tr -d '\n'
   ```

   Kết quả → secret `FCM_SERVICE_ACCOUNT_JSON_B64`. Satellite tự ký JWT RS256 (scope `firebase.messaging`) và đổi lấy access token, lưu cache đến 5 phút trước khi hết hạn; không dùng `Google.Apis.*`.
3. **Android:** thêm app Android trong Firebase, tải `google-services.json` đưa vào dự án Android (việc của prompt client sau này). Notification channel là `nx_messages`.
4. **iOS:** Firebase console → Project settings → Cloud Messaging → *Apple app configuration* → tải lên **APNs Authentication Key** (`.p8`) cùng Key ID và Team ID. FCM dùng khóa này để chuyển tiếp tới APNs cho iOS.

Chỉ lỗi `UNREGISTERED` / `NOT_FOUND` mới làm vô hiệu hóa thiết bị; `INVALID_ARGUMENT` và các lỗi 4xx khác không xóa token. `429`/`5xx` được thử lại theo `Retry-After` hoặc backoff.

## APNs (macOS)

Apple Developer → Certificates, Identifiers & Profiles → Keys → tạo key có *Apple Push Notifications service (APNs)*, tải `.p8` (chỉ tải được một lần).

- `APNS_KEY_ID` = Key ID, `APNS_TEAM_ID` = Team ID, `APNS_BUNDLE_ID` = bundle id của app macOS (dùng làm `apns-topic`).
- `APNS_USE_SANDBOX=true` cho staging (`api.sandbox.push.apple.com`); production dùng `api.push.apple.com`.

```bash
base64 -w0 AuthKey_XXXX.p8   # → APNS_AUTH_KEY_P8_B64
```

Token xác thực ES256 được làm mới mỗi 50 phút. Phản hồi `410` hoặc `400 BadDeviceToken` làm vô hiệu hóa thiết bị.

## WNS (Windows)

Microsoft Partner Center → app → Product management → WNS/MPNS → Application Registration. Lấy **Package SID** (`ms-app://s-1-15-2-…`) và **Application secret**:

- `WNS_CLIENT_ID` = Package SID, `WNS_CLIENT_SECRET` = secret.

Satellite dùng luồng `client_credentials` của `https://login.live.com/accesstoken.srf` với `scope=notify.windows.com` (luồng được tài liệu WNS mô tả); token được lưu cache đến 5 phút trước khi hết hạn. Tài liệu Microsoft hiện có không xác nhận luồng Entra ID thay thế, nên chưa có biến `WNS_TENANT_ID`; nếu sau này cần chuyển sang Entra ID thì thêm biến mới trong một prompt riêng.

**Chống SSRF:** channel URI do client gửi lên chỉ được chấp nhận khi là `https` và host kết thúc bằng `.notify.windows.com`; kiểm tra này chạy cả khi lưu thiết bị lẫn trước khi gửi. `404`/`410` làm vô hiệu hóa thiết bị.

## Thử lại

Mỗi job tối đa 5 lần: sau lần thất bại thứ 1, 2, 3, 4 chờ 10 giây, 1 phút, 5 phút, 30 phút; lần thứ 5 thất bại thì job chuyển `failed`. Job là `sent` khi ít nhất một thiết bị nhận.
