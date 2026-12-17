# Zalo personal (Zalo.Net)

Zalo.Net (owner's in-house library, .NET 10) speaks the Zalo Web Client protocol for **personal** accounts. Referenced **only** by `satellites/Nx.Connector.Zalo` (isolated satellite process communicating with `Nx.Host` via PostgreSQL inbox/outbox tables + `LISTEN/NOTIFY` + periodic sweep) — never referenced by `Nx.Host`, `Nx.Domain`, `Nx.Application`, or `Nx.Handlers`. Surface below verified against Zalo.Net source (`src/Zalo.Net/ZaloWebClient.cs`, `src/Zalo.Net.Contracts/ZaloModels.cs`, `src/Zalo.Net.WebSocket/ZaloWsListener.cs`). Re-verify on library upgrades.

## Packages

| Package | Use in Nx |
| :--- | :--- |
| `Zalo.Net.Contracts` | `IZaloClient`, records (`ZaloSessionMaterial`, `ZaloSession`, `ZaloMessageEvent`, …), `ZaloApiException` (`int? Code`), `ZaloDiagnosticsEvents` (DiagnosticSource). |
| `Zalo.Net` | `ZaloWebClient : IZaloClient` facade. |
| `Zalo.Net.Auth`, `Zalo.Net.Cryptography`, `Zalo.Net.WebSocket` | Transitive; do not call `LoginQrApis`/`ZaloWsListener` directly — go through `ZaloWebClient`. |
| `Zalo.Net.Bot` (`ZaloBotCluster`) | **Do not use** for Nx. It is a command/keyword bot framework; Nx needs its own account runtime, persistence, and state machine. |

Depend on `IZaloClient` in the adapter so it can be faked in tests.

## API surface used by the adapter

| Need | Zalo.Net member | Notes |
| :--- | :--- | :--- |
| Start QR login | `Task<ZaloQrSession> StartQrLoginAsync(ct)` (instance) | Returns `(Guid SessionId, string QrImageBase64, string QrCode, DateTimeOffset ExpiresAt)`; QR valid ~100 s. Runs the scan/confirm flow in a background task. |
| Poll QR | `Task<ZaloLoginState> PollQrStatusAsync(Guid sessionId, ct)` | `ZaloLoginStatus`: `Pending`, `Scanned` (gives `DisplayName`, `AvatarUrl`; confirm window extends ~60 s), `Connected`, `Expired`, `Declined`, `Failed` (`ErrorMessage` is a safe generic text), `NotFound`. |
| Take credentials | `ZaloSessionMaterial? ConsumePendingMaterial(Guid sessionId)` | **One-shot**: removes the QR session. Encrypt and persist immediately in the same flow. |
| Session material | `record ZaloSessionMaterial(string CookiesJson, string SecretKey, string Imei, string Uid, string UserAgent, string Language = "vi")` | This *is* the login. Treat like a password-equivalent credential. |
| Resume session | `static Task<ZaloSession> LoginWithSessionAsync(material, ct, IWebProxy? proxy = null)` | Returns `ZaloSession(Material, Uid, WsUrls, ServiceMap, PingIntervalMs, Proxy)`. The returned `Material` may carry a refreshed `SecretKey` — persist it back if changed. |
| Realtime | `Task RunWithReconnectAsync(material, IWebProxy? proxy = null, ct)` + events `MessageReceived` (`ZaloMessageEvent`), `StatusChanged` (`ZaloSessionStatusChanged(Uid, ZaloConnectionStatus, Reason?)`) | Backoff 2 s → 60 s with jitter. **Returns normally** (does not throw) on auth error, `SessionExpired`, `DuplicateConnection`, or cancellation — the adapter must watch `StatusChanged` to know why it stopped. |
| Send text | `static Task<ZaloSendResult> SendTextAsync(session, threadId, ZaloThreadType, text, ct)` | `ZaloSendResult(MsgId, CliMsgId)`. |
| Send image | `static SendAttachmentAsync(session, threadId, type, byte[] fileBytes, fileName, caption?, ct)` / instance `SendImageAsync(...)` | Image only. **Video/file outbound: not exposed on the public facade — verify in Zalo.Net source before advertising `Video`/`File` capability** (TBD). |
| Reply | `static SendQuoteMessageAsync(session, threadId, type, text, quoteMsgId, quoteCliMsgId, quoteSenderUid, quoteContent, quoteTs, ct)` | Needs both ids of the quoted message → store `MsgId` **and** `CliMsgId` for every Zalo message. |
| Recall | `static UndoMessageAsync(session, threadId, msgId, cliMsgId, type, ct)` | |
| Reaction | `static AddReactionAsync(session, threadId, msgId, cliMsgId, type, ZaloReactionType, ct)` | Optional v1. |
| Typing / seen | instance `SendTypingAsync(session, threadId, type, ct)`, `SendSeenV2Async(session, threadId, type, lastMsgId, ct)` | `PrivacyOptions` (`ZaloPrivacyOptions(BlockTyping, BlockDelivered, BlockSeen)`) exists; default Nx: send seen only when an agent actually opens the conversation. |
| Profile | `static GetUserInfoAsync(session, userId, ct)` → `ZaloUserProfile(Uid, DisplayName, AvatarUrl)`; instance `GetMiniProfilesAsync(session, string[] userIds, ct)` | Avatar URL → re-host. |
| Backfill | instance `GetLastMessagesAsync(session, string[]? threadIds, ct)`, `GetCloudMessagesAsync(session, convId, globalMsgId, isOld, count, ct)` → `ZaloHistoryMessage` | Use after re-login / node restart; feed through the same dedupe pipeline. |
| Avoid | `LoginByPasswordAsync`, friend/group admin APIs, `UpdateProfileAsync`, labels/quick-message APIs | Nx keeps tags/quick replies in its own DB; mutating the customer-facing Zalo account from Nx is out of scope. |

## Inbound mapping (`ZaloMessageEvent`)

Fields: `MsgId, CliMsgId, MsgType, UidFrom, IdTo, DisplayName, ThreadId, ThreadType, TimestampMs, object? Content, IReadOnlyList<ZaloAttachment>? Attachments, bool IsSelf, string? RawJson, MentionedUids, IsMentionAll`.

- Dedupe key: `MsgId` scoped to channel account. Keep `CliMsgId` too (needed for quote/recall).
- `ThreadType == Group` → drop in v1 (log counter only).
- `IsSelf == true` → `OutboundEcho` (sent by a human on the phone or by Nx). Match `CliMsgId` against our pending outbound first.
- Attachments: `ZaloAttachment(Url, FileName, Type)` where `Type` is the msgType (`chat.photo`, `chat.gif`, `chat.video.msg`, `share.file`, `chat.voice`). Re-host.
- `Content` is `object?` (string for text, JSON node for rich types) — normalize defensively; unknown types become `UnsupportedContent` placeholders with `RawJson` kept (encrypted, short retention) for later parser upgrades.
- The listener periodically re-requests recent messages (`HistorySyncInterval`, default 30 s) and after reconnect, so **duplicates are normal**.

## Account lifecycle

```text
connect: admin starts via Nalix packet (`OmnichannelOpCode` in `contracts/Nx.Contracts.Omnichannel`) → `Nx.Host` enqueues connect job in PostgreSQL outbox + `NOTIFY` → `satellites/Nx.Connector.Zalo` runs BeginConnect = StartQrLoginAsync and writes QR state back → `Nx.Host` pushes QR to client (via Nalix `SendAsync`)
         → poll until Connected → ConsumePendingMaterial → encrypt+persist → LoginWithSessionAsync
         → verify uid not already connected in this org (and warn if connected in another org: TBD policy)
         → state active → RunWithReconnectAsync loop
running: StatusChanged Reconnecting/Disconnected → degraded (auto-recovers)
         SessionExpired (WS close 3003 / auth error codes) → needs_relogin
         DuplicateConnection (WS close 3000: same account opened Zalo Web elsewhere) → needs_relogin + hint "close Zalo Web / other tools"
relogin: same QR flow; on success compare uid == stored uid (refuse silent account swap) → Backfill since last seen into `omni_inbound_event`
```

- One live listener per Zalo uid **globally** in `satellites/Nx.Connector.Zalo`; refuse a second connection for the same uid (it would kick the first with `DuplicateConnection`).
- Do not auto-loop re-login: QR needs a human with the phone. Notify org admins; keep inbound history intact.
- Proxy: `ZaloWebClient(IWebProxy? proxy)` supports per-account proxies. TBD whether Nx offers per-account egress IPs (may reduce correlated bans in SaaS where many accounts share a satellite egress IP).
- Persist `last_event_at`, `last_status`, `last_status_reason` (safe text) per account for the admin UI.
- Ban/lock detection: not a distinct status in Zalo.Net; treat repeated `SessionExpired` immediately after successful re-login, or send failures with auth codes, as "possibly restricted" and surface it. TBD: map specific `ZaloApiException.Code` values once observed.

## ToS risk — mandatory UI and policy

Zalo.Net's own disclaimer: it is independent, not affiliated with or authorized by VNG/Zalo; operators are responsible for complying with Zalo's Terms. Using a personal account through an unofficial client can lead to the account being locked.

- Connect dialog: explicit warning text (Vietnamese + English), checkbox acknowledgement by an org admin; persist `{admin_user_id, acknowledged_at, warning_version}`. Re-acknowledge when the warning text version changes.
- Inbox header badge on every Zalo personal inbox: "Unofficial connection — account may be restricted by Zalo".
- Recommend Zalo OA (when available) for high-volume use.
- Product limits: no broadcast, no auto-friend, no scraping contact lists, outbound only in reply to existing threads (TBD: allow agent-initiated first message to a known contact?), conservative send rate, no bots in v1.
- Self-host and SaaS have identical warnings; SaaS ToS must make the org responsible for the accounts it connects.
