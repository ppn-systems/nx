# Push providers (Nx.FCM)

`Nx.FCM` là satellite gửi push: đọc `notification_outbox` từ PostgreSQL (`LISTEN/NOTIFY` kênh `nx_push` + quét lại mỗi 15 giây) rồi gửi qua **FCM** (Android), **APNs** (iOS / macOS) và **WNS** (Windows). Satellite chỉ gọi HTTPS ra ngoài, không mở cổng nào.

**Quyền riêng tư:** payload chỉ gồm id (`v`, `kind`, `organization`, `room`, `seq`, `conversation`, `reason`) và chuỗi cố định theo `locale` (ví dụ `"Bạn có tin nhắn mới"`). Không bao giờ có nội dung tin nhắn, tên file, tên phòng hay dữ liệu liên hệ. Log chỉ ghi id, provider, mã HTTP và *fingerprint* token (8 ký tự hex đầu của SHA-256), không ghi token hay khóa.

Mỗi provider là tùy chọn: thiếu cấu hình thì provider đó bị tắt. Job mà mọi thiết bị đều thuộc provider đã tắt sẽ được đánh dấu `no_device` với `last_error = provider_disabled`. Service thuộc compose profile `push`; `remote-deploy.sh` tự bật profile khi ít nhất một provider đủ khóa (và dừng, xóa container khi không còn provider nào). Chạy tay: `docker compose --profile push up -d`. `deploy.yml` bỏ trống cả nhóm khóa của provider cấu hình dở dang và in cảnh báo.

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
3. **Android:** thêm app Android trong Firebase, tải `google-services.json` đưa vào `app/Nx.Android/` (không commit — xem mục *Android (FCM)* bên dưới). Notification channel là `nx_messages`.
4. **iOS:** app iOS dùng **token APNs gốc trực tiếp**, không dùng Firebase iOS SDK (xem mục *iOS (APNs trực tiếp, không dùng Firebase)* bên dưới).

Chỉ lỗi `UNREGISTERED` / `NOT_FOUND` mới làm vô hiệu hóa thiết bị; `INVALID_ARGUMENT` và các lỗi 4xx khác không xóa token. `429`/`5xx` được thử lại theo `Retry-After` hoặc backoff.

Một push chưa gửi được sau 1 giờ kể từ `due_at` bị chuyển sang trạng thái `failed` (`last_error = 'expired'`); timeout của nhà cung cấp (30 giây) được thử lại như lỗi tạm thời; worker thoát với mã 1 nếu một thành phần dừng bất thường để trình giám sát khởi động lại.

Mỗi request gửi tới FCM, APNs và WNS đều mang thời hạn 1 giờ tính từ lúc gửi (`android.ttl`, `apns-expiration`, `X-WNS-TTL`), nên thiết bị đang tắt không nhận lại thông báo đã cũ sau đó nhiều giờ.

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

## Cuộc trò chuyện với khách hàng: ai được báo, khi nào

Chỉ báo cho cuộc trò chuyện với một khách (không báo nhóm) và chỉ cho thành viên đang hoạt động, chưa bị xóa dữ liệu. Payload có `kind` = `conversation`, chỉ gồm id và lý do.

- **Khách nhắn tin** (`reason` = 7): mỗi người đang được giao nhận một thông báo. Không báo khi đó là tin do chính tài khoản kênh gửi, tin lịch sử (cũ hơn mọi tin đã lưu, hoặc đã gửi quá 1 giờ), cuộc trò chuyện đang tắt thông báo, hoặc chưa giao cho ai (kể cả khi tin mới mở lại cuộc đã xử lý xong và chế độ tự chia gỡ người cũ).
- Không tạo thêm thông báo cho một người khi thông báo trước về cuộc đó còn đang chờ gửi, đang gửi, hoặc mới gửi trong vòng 1 phút.
- **Được giao** (`reason` = 8): báo cho người mới được thêm vào, dù do quản lý giao, hệ thống tự chia hay chuyển cấp. Người tự nhận hoặc trả lời đầu tiên không nhận thông báo. Tắt thông báo không chặn loại này. Khách quay lại được chia lại đúng người cũ vẫn báo như một lần giao.

## Lời nhắc đến giờ: ai được báo

Đến giờ của một lời nhắc trên Bảng tin, phòng nhận một dòng hệ thống và mỗi người cần báo nhận một thông báo (`reason` = 9, cùng các khóa dữ liệu như tin nhắn chat, không có tiêu đề hay nội dung lời nhắc).

- Được báo: mọi thành viên của phòng tại lúc đến giờ, kể cả người chỉ nhận thông báo khi được nhắc tên. Người đặt lời nhắc luôn được báo, kể cả khi đang tắt thông báo phòng.
- Không báo: người đang tắt thông báo phòng hoặc chọn mức "không thông báo" (trừ người đặt), người đã rời phòng.
- Cuộc trò chuyện riêng mà người đặt không còn được phép nhắn: không ai được báo, kể cả người đặt; không có dòng hệ thống nào, lời nhắc chỉ được đánh dấu đã xử lý.
- Phòng đã đóng hoặc lưu trữ, hoặc trễ quá 1 giờ (ví dụ máy chủ ngừng chạy): lời nhắc chỉ được đánh dấu đã xử lý, không báo ai. Khi nâng cấp, các lời nhắc cũ đã quá giờ cũng được đánh dấu như vậy.

## Client setup (đăng ký thiết bị push)

Client đăng ký token qua gói Nalix `RegisterPushDevice` (`0x1020`) **sau khi đăng nhập**; không có endpoint HTTP nào. Server gắn token với thành viên và device session hiện tại, và vô hiệu hóa (không xóa) các thiết bị của session khi đăng xuất hoặc khi session bị thu hồi. Tối đa 20 thiết bị hoạt động cho mỗi thành viên; thiết bị cũ nhất bị vô hiệu hóa khi vượt quá.

### Android (FCM)

- File `google-services.json` **không bao giờ được commit**. `app/Nx.Android/Nx.Android.csproj` chỉ đưa file vào build khi nó tồn tại cạnh csproj (`Condition="Exists('google-services.json')"`). Không có file: app vẫn build và chạy, nhưng nguồn token trả về `null` và ghi log một lần (không có push).
- Trên CI, lưu nội dung file làm GitHub secret và ghi ra file trước bước build, ví dụ:

  ```bash
  echo "$GOOGLE_SERVICES_JSON_B64" | base64 -d > app/Nx.Android/google-services.json
  dotnet build app/Nx.Android/Nx.Android.csproj -c Release
  ```

  `ApplicationId` (`com.nx.chat`) phải khớp tên package đã đăng ký trong Firebase.
- Android 13+ hỏi quyền `POST_NOTIFICATIONS` lúc chạy; kênh thông báo là `nx_messages`.

### iOS (APNs trực tiếp, không dùng Firebase)

- iOS đăng ký **token APNs gốc** (`provider = apns`, `platform = ios`), không nhúng Firebase iOS SDK. `Nx.FCM` gửi tới token này bằng `ApnsSender`.
- Vì vậy `NX_APNS_BUNDLE_ID` (`APNS_BUNDLE_ID`) **phải bằng bundle id của app iOS** (đây là `apns-topic`), và `APNS_KEY_ID` / `APNS_TEAM_ID` / `.p8` phải thuộc cùng Apple Developer team. Dùng `APNS_USE_SANDBOX=true` với build `aps-environment = development`.
- `app/Nx.iOS/Entitlements.plist` khai báo `aps-environment` (`development`); đổi thành `production` cho bản phát hành. File chỉ được tham chiếu cho build thiết bị (`ios-arm64`), simulator không dùng.
- Cần App ID bật capability *Push Notifications* và provisioning profile tương ứng.

### Bấm vào thông báo (Android, iOS)

- Thông báo tin nhắn mở đúng phòng; thông báo về khách hàng mở đúng cuộc trò chuyện trong mục khách hàng; thông báo về announcement mở mục *Thông báo* trong Cài đặt. App chỉ mở được những gì tài khoản đã đăng nhập vốn có: dữ liệu đi kèm thông báo chỉ gồm id, và bị bỏ qua nếu thiếu hoặc sai định dạng.
- Nếu thông báo thuộc một tổ chức khác, app khôi phục tài khoản đã lưu dùng gần nhất của tổ chức đó.
- App chờ khi đang khóa, khi còn thông báo quyền riêng tư chưa được chấp nhận, hoặc khi chưa đăng nhập tài khoản của tổ chức đó, rồi mở sau. Đích đến bị bỏ sau 10 phút hoặc khi người dùng tự đăng xuất.
- Phòng chưa có trong danh sách: app hiện danh sách hội thoại và mở phòng nếu nó xuất hiện trong 30 giây, trừ khi người dùng đã mở phòng khác hoặc đổi tài khoản.
- Push đến khi app đang ở trước mặt trên iOS không hiện gì.

#### Kiểm tra trên thiết bị (làm riêng cho Android và iOS)

- [ ] Khởi động nguội (app đã bị đóng hẳn): bấm thông báo mở đúng phòng.
- [ ] App chạy nền: bấm thông báo mở đúng phòng; phòng đang mở sẵn giữ nguyên chữ đang gõ.
- [ ] Workspace đang khóa (khóa tay, hoặc quá thời gian chờ): vẫn ở màn hình khóa; mở khóa xong thì phòng mở ra.
- [ ] Đã đăng xuất: hiện màn hình đăng nhập; đăng nhập trong 10 phút thì phòng mở ra.
- [ ] Hai tổ chức: khởi động nguội rồi bấm thông báo của tổ chức không dùng gần nhất; phòng của tổ chức đó mở ra.
- [ ] Khách nhắn vào cuộc trò chuyện được giao khi app đã đóng: có thông báo; bấm vào mở đúng cuộc trò chuyện.
- [ ] Người khác giao một cuộc trò chuyện cho mình: có thông báo; bấm vào mở đúng cuộc trò chuyện.
- [ ] Thông báo announcement: mở mục *Thông báo* với phần chi tiết.
- [ ] Android: mở lại app từ danh sách app gần đây không mở lại đích của lần bấm trước.

Desktop (Windows WNS, macOS APNs) chưa nằm trong phạm vi này.
