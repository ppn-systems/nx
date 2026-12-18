# Push providers (dành riêng cho Nx.FCM)

Payload push không bao giờ chứa nội dung tin nhắn. Các giá trị dưới đây chưa được dùng cho đến khi `Nx.FCM` có mặt.

## FCM (Android/iOS, HTTP v1)

Firebase console → Project settings → Service accounts → Generate new private key (JSON).
`FCM_PROJECT_ID` = project id. Secret `FCM_SERVICE_ACCOUNT_JSON_B64`:

```bash
base64 -w0 service-account.json   # macOS: base64 -i service-account.json | tr -d '\n'
```

## APNs (macOS)

Apple Developer → Certificates, Identifiers & Profiles → Keys → tạo key APNs, tải `.p8` (một lần).
`APNS_KEY_ID` = Key ID, `APNS_TEAM_ID` = Team ID, `APNS_BUNDLE_ID` = bundle id, `APNS_USE_SANDBOX=true` cho staging.

```bash
base64 -w0 AuthKey_XXXX.p8   # → APNS_AUTH_KEY_P8_B64
```

## WNS (Windows)

Microsoft Partner Center → app → Product management → WNS/MPNS → Application Registration (Azure AD).
`WNS_CLIENT_ID` = Application (client) ID; `WNS_CLIENT_SECRET` = client secret.
