# Facebook Page Messenger

Scope v1: Page Messenger messages only (no comments, no Instagram). Verify details against Meta's Messenger Platform docs at implementation time; Meta changes policy frequently (e.g., several message tags were retired in 2026).

## App, permissions, review

- One Meta app per deployment (SaaS: Nx's app). Product: Messenger + Webhooks.
- Permissions: `pages_messaging` (send/receive), `pages_manage_metadata` (subscribe app to Page webhooks), `pages_show_list` (list Pages the admin manages). Verify current minimal set in Meta docs before App Review.
- Until App Review grants **Advanced Access**, the app only works with users who hold a role on the app — plan review (privacy policy URL, screencast, data deletion callback) before GA. Business verification likely required.
- Connect flow: org admin does Facebook Login in the client (system browser + PKCE, loopback/custom-scheme redirect — no new server HTTP endpoint; `satellites/Nx.Sidecar` is allowed only for webhooks, S3 presign, and `/healthz`) → client sends the short-lived user token to `Nx.Host` over a Nalix packet (`OmnichannelOpCode` in `contracts/Nx.Contracts.Omnichannel`) → `Nx.Host` dispatches via PostgreSQL outbox to `satellites/Nx.Connector.Messenger`, which exchanges it for a long-lived user token (TBD: confirm Meta supports this public-client flow; fallback is an OAuth redirect handler counted as part of the "Facebook inbound" sidecar surface — needs owner sign-off) → list Pages → admin picks Page(s) → fetch **Page access token** → `POST /{page-id}/subscribed_apps` with `subscribed_fields=messages,message_echoes,message_deliveries,message_reads` (add `messaging_postbacks` only if we ever send buttons).
- Page tokens derived from a long-lived user token do not expire on a timer but are invalidated by password change, admin removal, permission revocation, or app de-authorization → handle `OAuthException` (code 190) as `needs_relogin`.
- Store Page token envelope-encrypted; never send to clients. Discard the user token after Page tokens are obtained (TBD: keep for re-listing Pages?).
- A Page can be connected to at most one Nx org (unique on `page_id` across the deployment); refuse and tell the admin otherwise.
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

- Attachments: `message.attachments[]` with `type` (`image`, `video`, `audio`, `file`, `fallback`, …) and `payload.url` — CDN URL, time-limited → re-host promptly.
- `message.reply_to.mid` → `ReplyTo`.
- `sender.id` is a **Page-scoped ID (PSID)**: the same person has a different PSID per Page. Never use it as a cross-Page identity.
- Profile: `GET /{psid}?fields=first_name,last_name,profile_pic` with the Page token (availability depends on permissions/user privacy — treat as optional; re-host `profile_pic`).

## Send API rules (`satellites/Nx.Connector.Messenger`)

Outbound Meta Graph API calls run in the isolated `satellites/Nx.Connector.Messenger` satellite process, triggered by `Nx.Host` via the PostgreSQL outbox table + `LISTEN/NOTIFY` (+ periodic sweep).

- `POST /{page-id}/messages` (or `/me/messages` with Page token): `recipient.id = PSID`, `messaging_type`, `message` (`text` or `attachment`). Store returned `message_id` as provider id.
- **Standard window:** `messaging_type = RESPONSE` allowed within 24 h of the customer's last inbound message (`conversation.last_customer_message_at`).
- **After 24 h, ≤ 7 days:** `messaging_type = MESSAGE_TAG`, `tag = HUMAN_AGENT` — only for messages typed by a human agent in response to the customer's issue. Composer shows "Human agent reply (outside 24h)"; server stamps the tag only when the request comes from an agent action (never from automation/quick-reply bulk).
- `CONFIRMED_EVENT_UPDATE`, `POST_PURCHASE_UPDATE`, `ACCOUNT_UPDATE` were retired by Meta in 2026 (requests rejected) — do not implement; out-of-window business notifications require Meta's utility message templates (out of scope v1, TBD).
- > 7 days: composer disabled with explanation; server rejects with `WindowClosed` before calling Meta.
- Typing/seen: `sender_action` = `typing_on` / `mark_seen`; best-effort, inside window only.
- Recall: Messenger Send API has no unsend for Page messages — capability `Recall` is **off** for Messenger (verify in current docs).
- Error handling: code 190 → `AuthExpired`/`needs_relogin`; codes indicating outside window / user unavailable (e.g., 10, 551, 2018xxx sub-codes — verify against docs) → non-retryable; throttling codes (4, 17, 32, 613) → retry with backoff. Keep a code→`ChannelError` table in one place.

**Implementation status:** the outbound send is implemented in `satellites/Nx.Connector.Messenger` (text only, `messaging_type = RESPONSE`, Page token read from `NX_MESSENGER_PAGE_TOKEN_<pageId>`). `MESSAGE_TAG`/`HUMAN_AGENT`, the proactive `WindowClosed` check, attachments, the inbound webhook, the Page connect flow and the Page-token store are not implemented yet.

## Data deletion & privacy

- Implement Meta's data deletion callback (signed request) on `satellites/Nx.Sidecar`: resolves PSID → contact identity in the owning org and triggers the org's contact-deletion workflow; return the required confirmation code/status URL.
- Do not use Messenger data for anything other than serving the conversation (Meta platform terms + PDPL purpose limitation).
