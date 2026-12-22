# Facebook Page Messenger

Scope v1: Page Messenger messages only (no comments, no Instagram). Verify details against Meta's Messenger Platform docs at implementation time; Meta changes policy frequently (e.g., several message tags were retired in 2026).

## App, permissions, review

- One Meta app per deployment (SaaS: Nx's app). Product: Messenger + Webhooks.
- Permissions: `pages_messaging` (send/receive), `pages_manage_metadata` (subscribe app to Page webhooks), `pages_show_list` (list Pages the admin manages). Verify current minimal set in Meta docs before App Review.
- Until App Review grants **Advanced Access**, the app only works with users who hold a role on the app — plan review (privacy policy URL, screencast, data deletion callback) before GA. Business verification likely required.
- Connect flow (v1): paste-a-Page-token. An organization admin (`omnichannel.channel_account.manage`) sends the **Page ID**, a **long-lived Page access token** and a display name in `ConnectAccessTokenAccount` (`0x400C`: `ChannelAccountId`, `Kind`, `ExternalAccountId`, `DisplayName`, `AccessToken`; reply `MutationResult`; the Page id must be digits, the platform's `ExternalAccountIdFormat`) over the encrypted Nalix channel. The Host checks the format only (no HTTP from the Host), encrypts the token with `ChaChaPageTokenProtector` (Nalix ChaCha20-Poly1305; key `NX_PAGE_TOKEN_KEY` = base64 of 32 bytes on the Host and `connector-messenger` only; working key `HmacKeccak256(master, "nx:facebook-page-token:v1")`; blob `0x01 ‖ nonce(12) ‖ tag(16) ‖ ciphertext`; AAD `nx-facebook-page-token:v1:{organization:D}:{account:D}`), stores it in `omni_channel_account.session_material_encrypted`, creates the `facebook_page` account (`Active`), and audits it (`ChannelAccountConnected = 19`). The token is write-only: never returned, logged, audited or put in a NOTIFY payload. Without the key the Host answers `Unavailable`. A Page id already connected anywhere is `Conflict`. `DisconnectChannelAccount` (`0x4006`) on a Facebook account soft-disables it (`Disabled`/`disconnected`), wipes the token, keeps the Page id and audits it (`ChannelAccountDisconnected = 20`); reconnect is connecting again (`ReconnectChannelAccount` is `Invalid` for Facebook). The connector reads and decrypts the token from the database per delivery pass; there is no environment source for the token; missing material fails with `page_token_missing`, unreadable material (wrong key, tampered blob, key unset) with `page_token_unreadable`. Facebook Login / OAuth, Graph-side token verification and `POST /{page-id}/subscribed_apps` are follow-ups (the Page must still be subscribed to the app's webhook by the operator).
- Page tokens derived from a long-lived user token do not expire on a timer but are invalidated by password change, admin removal, permission revocation, or app de-authorization → handle `OAuthException` (code 190) as `needs_relogin`.
- Store Page token envelope-encrypted; never send to clients. Discard the user token after Page tokens are obtained (TBD: keep for re-listing Pages?).
- A Page can be connected to at most one Nx organization (unique on `page_id` across the deployment); refuse and tell the admin otherwise.
- If the Page uses other Messenger apps, Meta **Conversation Routing** (successor to Handover Protocol) decides which app owns threads; Nx must be the default/primary app for the Page or messages may not reach us. Surface this in the connect checklist.

## Webhook endpoint (`satellites/Nx.Sidecar`)

- `GET` verification: if `hub.mode == "subscribe"` and `hub.verify_token` matches the configured token (constant-time compare), return `hub.challenge` as `text/plain` 200; else 403.
- `POST` events:
  1. Read the **raw body bytes** (cap size, e.g. 1 MiB; TBD exact).
  2. Header `X-Hub-Signature-256: sha256=<hex>` — compute `HMACSHA256(appSecret, rawBody)`, compare with `CryptographicOperations.FixedTimeEquals`. Missing/invalid → 401, log (no body), do not stage. Support two app secrets during rotation.
  3. Parse minimally (source-gen JSON): `object == "page"`, each `entry[].id` (Page id) → channel account. Unknown Page → 200 + metric (do not make Meta retry forever).
  4. Insert one staging row per `entry[].messaging[]` item in one transaction; commit; 200.
- Respond fast; Meta retries failures and, if deliveries keep failing (~1 h), disables the webhook / unsubscribes the app — then events stop until re-subscribed. Monitor delivery health and add an admin "re-subscribe" action plus a periodic `GET /{page-id}/subscribed_apps` check.
- Payloads may batch multiple entries/events and arrive out of order or duplicated.

## Event mapping (`entry[].messaging[]`)

| Event | Detection | Normalized | Dedupe key |
| :--- | :--- | :--- | :--- |
| Customer message | `message` present, no `is_echo` | `InboundMessage`; `sender.id` = PSID, `recipient.id` = Page id | `message.mid` |
| Echo | `message.is_echo == true` | `OutboundEcho` (sent via Page Inbox, another app, or Nx); `app_id` tells which app; match `metadata`/`mid` to our send | `message.mid` |
| Delivery | `delivery` | `DeliveryUpdate` with `watermark` (and `mids` if present) | `delivery:{psid}:{watermark}` |
| Read | `read` | `ReadUpdate` with `watermark` | `read:{psid}:{watermark}` |
| Unsend by customer | `message.is_deleted == true` (verify field name in current docs) | `RecallNotice` | `del:{mid}` |
| Reaction | `reaction` (requires `message_reactions` field; optional) | `ReactionNotice` | `react:{mid}:{action}:{emoji}` |

- Attachments: `message.attachments[]` with `type` (`image`, `video`, `audio`, `file`, `fallback`, …) and `payload.url` — CDN URL, time-limited → re-host promptly. The Sidecar stages it as `InboundEventAttachment(Type, SourceUrl)` with placeholder `[<type>]` (`[attachment]` when the type is empty, `[message]` without attachments); the **Host never fetches provider media**.
- `message.reply_to.mid` → `ReplyTo`.
- `sender.id` is a **Page-scoped ID (PSID)**: the same person has a different PSID per Page. Never use it as a cross-Page identity.
- Profile: `GET /{psid}?fields=first_name,last_name,profile_pic` with the Page token (availability depends on permissions/user privacy — treat as optional; re-host `profile_pic`).

## Inbound attachment re-hosting (`satellites/Nx.Connector.Messenger`)

- The Messenger connector (never `Nx.Host`, never `Nx.Sidecar`) re-hosts the **first** attachment of a staged event: it claims awaiting-media rows (`IInboundMediaStore.ClaimMediaEventsAsync`), downloads inside an SSRF guard, writes the bytes to the private bucket under a server-built, organization-scoped key (`StorageDomainPolicy.BuildObjectKey(organization, OmniMedia, id)`), records a committed `OmniMedia` storage object and rewrites the payload (`ObjectId`, sniffed `ContentType`, `SizeBytes`, generated `FileName`; no `sourceUrl` key). The Host then attaches the object only if it is a committed `OmniMedia` object of the same organization.
- Guard: https only, no userinfo, host must end (label boundary) with `NX_MESSENGER_MEDIA_HOST_SUFFIXES` (default `fbcdn.net, fbsbx.com`), every redirect hop (max 3) and every resolved address re-validated, connect-time address re-check, no proxy/cookies/`Authorization` (never send the Page token to a CDN), body capped while streaming (`NX_MESSENGER_MEDIA_MAX_BYTES`, default and maximum 25 MB), hard timeout (`NX_MESSENGER_MEDIA_TIMEOUT_SECONDS`, 30 s), at most `NX_MESSENGER_MEDIA_CONCURRENCY` (2) downloads per process. The sniffed type must agree with the provider type (`image`/`video`/`audio`; `file` accepts anything and is never inlined).
- Retry: 15, 30, 60, 120 s (5 attempts); permanent failure or exhaustion rewrites the payload **without any URL** (`last_error = media_dead_letter:<code>`), and the customer's text/placeholder message is still delivered. Without `NX_S3_BUCKET` every event is completed at once (`media_not_configured`).
- Hold: the Host claim skips an awaiting-media event for 10 minutes (`IInboundMediaStore.MediaHold`); after that it applies the placeholder body (`[image]`) and logs `InboundMediaHoldExpired`. A down connector degrades, it never blocks messages.

## Send API rules (`satellites/Nx.Connector.Messenger`)

Outbound Meta Graph API calls run in the isolated `satellites/Nx.Connector.Messenger` satellite process, triggered by `Nx.Host` via the PostgreSQL outbox table + `LISTEN/NOTIFY` (+ periodic sweep).

- `POST /{page-id}/messages` (or `/me/messages` with Page token): `recipient.id = PSID`, `messaging_type`, `message` (`text` or `attachment`). Store returned `message_id` as provider id.
- **Standard window:** `messaging_type = RESPONSE` allowed within 24 h of the customer's last inbound message (`conversation.last_customer_message_at`).
- **After 24 h, ≤ 7 days:** `messaging_type = MESSAGE_TAG`, `tag = HUMAN_AGENT` — only for messages typed by a human agent in response to the customer's issue. Composer shows "Human agent reply (outside 24h)"; server stamps the tag only when the request comes from an agent action (never from automation/quick-reply bulk).
- `CONFIRMED_EVENT_UPDATE`, `POST_PURCHASE_UPDATE`, `ACCOUNT_UPDATE` were retired by Meta in 2026 (requests rejected) — do not implement; out-of-window business notifications require Meta's utility message templates (out of scope v1, TBD).
- > 7 days: composer disabled with explanation; server rejects with `WindowClosed` before calling Meta.
- Typing/seen: `sender_action` = `typing_on` / `mark_seen`; best-effort, inside window only.
- Recall: Messenger cannot recall: no Graph API unsend; the server refuses recall on a `FacebookPage` account with `Invalid`.
- Error handling: code 190 → `AuthExpired`/`needs_relogin`; codes indicating outside window / user unavailable (e.g., 10, 551, 2018xxx sub-codes — verify against docs) → non-retryable; throttling codes (4, 17, 32, 613) → retry with backoff. Keep a code→`ChannelError` table in one place.

**Implementation status:** the outbound send is implemented in `satellites/Nx.Connector.Messenger` (text only, `messaging_type = RESPONSE`, Page token read from the encrypted database store only). Deploy wiring of `NX_PAGE_TOKEN_KEY` is done (required by the deploy workflow when `messenger` is enabled). `MESSAGE_TAG`/`HUMAN_AGENT`, the proactive `WindowClosed` check, attachments, the inbound webhook, the Facebook Login/OAuth connect flow, Graph-side token verification and automatic `subscribed_apps` and ignoring `Disabled` Pages on inbound are not implemented yet (the paste-token connect and the encrypted Page-token store are).

## Data deletion & privacy

- Implement Meta's data deletion callback (signed request) on `satellites/Nx.Sidecar`: resolves PSID → contact identity in the owning organization and triggers the organization's contact-deletion workflow; return the required confirmation code/status URL.
- The PSID is not retained in processed inbound events beyond the redaction window (payload becomes `{}` 24 h after processing; the `mid` event key stays).
- Do not use Messenger data for anything other than serving the conversation (Meta platform terms + PDPL purpose limitation).
