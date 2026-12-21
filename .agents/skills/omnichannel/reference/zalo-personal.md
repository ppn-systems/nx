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
| Send image | `static SendAttachmentAsync(session, threadId, ZaloThreadType, byte[] fileBytes, fileName, caption?, ct)` / instance `SendImageAsync(...)` | Image only; the connector uses the static call (`IZaloSessionApi.SendImageAsync`) with the message body as caption. **Video/file outbound: the public facade of Zalo.Net 1.1.0 exposes only `SendAttachmentAsync`/`SendImageAsync` (no file/video/voice send)**, so the connector fails non-image jobs with `attachment_kind_not_supported`. Re-verify on library upgrades. |
| Reply | `static SendQuoteMessageAsync(session, threadId, type, text, quoteMsgId, quoteCliMsgId, quoteSenderUid, quoteContent, quoteTs, ct)` | Needs both ids of the quoted message → store `MsgId` **and** `CliMsgId` for every Zalo message. |
| Recall | `static UndoMessageAsync(session, threadId, msgId, cliMsgId, type, ct)` | Agent recall via connector command kind 12 (`Recall`) |
| Reaction | `static AddReactionAsync(session, threadId, msgId, cliMsgId, type, ZaloReactionType, ct)` | Optional v1. |
| Typing / seen | instance `SendTypingAsync(session, threadId, type, ct)`, `SendSeenV2Async(session, threadId, type, lastMsgId, ct)` | `PrivacyOptions` (`ZaloPrivacyOptions(BlockTyping, BlockDelivered, BlockSeen)`) exists; default Nx: send seen only when an agent actually opens the conversation. |
| Profile | `static GetUserInfoAsync(session, userId, ct)` → `ZaloUserProfile(Uid, DisplayName, AvatarUrl)`; instance `GetMiniProfilesAsync(session, string[] userIds, ct)` | Avatar URL → re-host. |
| Backfill | instance `GetLastMessagesAsync(session, string[]? threadIds, ct)`, `GetCloudMessagesAsync(session, convId, globalMsgId, isOld, count, ct)` → `ZaloHistoryMessage` | Use after re-login / node restart; feed through the same dedupe pipeline. |
| Avoid | `LoginByPasswordAsync`, `UpdateProfileAsync`, group administration APIs, bulk phone-lookup and contact-list enumeration APIs | Friend request / find-by-phone and conversation pin/mute/label sync are policy-allowed per [Scope policy](#scope-policy-owner-decision-2026-12-20) but **not yet implemented**; label sync is default OFF. Nx keeps tags and quick replies in its own DB (Zalo labels are never the source of truth). |

## Inbound mapping (`ZaloMessageEvent`)

Fields: `MsgId, CliMsgId, MsgType, UidFrom, IdTo, DisplayName, ThreadId, ThreadType, TimestampMs, object? Content, IReadOnlyList<ZaloAttachment>? Attachments, bool IsSelf, string? RawJson, MentionedUids, IsMentionAll`.

- Dedupe key: `MsgId` scoped to channel account. Keep `CliMsgId` too (needed for quote/recall).
- `ThreadType == Group` → kept end to end (prompt 313): the mapper enqueues the frame with `IsGroup`, the group id in `ThreadId` and the sender in `UidFrom`/`DisplayName`; the Host stores it as a group conversation. See [Scope policy](#scope-policy-owner-decision-2026-12-20).
- `IsSelf == true` → `OutboundEcho` (sent by a human on the phone or by Nx). Match `CliMsgId` against our pending outbound first.
- Attachments: `ZaloAttachment(Url, FileName, Type)` where `Type` is the msgType (`chat.photo`, `chat.gif`, `chat.video.msg`, `share.file`, `chat.voice`). Re-hosted by the connector (see **Media re-hosting** below); the provider URL never leaves the connector.
- `Content` is `object?` (CLR string, `JsonElement`, or `JsonNode` live; a plain string in history). One classifier (`Inbound/ZaloContentClassifier.cs`) decides the body; the mapper only asks it:
  - text types (`webchat`, `chat.text`, `text`, empty) → the text string (also when the live listener delivers a `JsonValue`); non-string content → `[unsupported]`;
  - the five download types → attachments re-hosted as before;
  - `chat.sticker` → image attachment from `Content.thumb` else `href` (https only), re-hosted like a photo; no usable URL → `[sticker]`;
  - `chat.recommended` with no action → link card `title\nhref` (title capped at 300 chars, href only when absolute http/https); action `recommened.misscall`/`recommened.calltime` (Zalo's own spelling; the corrected spelling is also accepted) → `[call.missed]` / `[call.answered]`, never any provider value; any other action → `[unsupported]`;
  - every other type → `[unsupported]`. `RawJson` and provider JSON are never stored or logged.
  - History backfill keeps text only; every non-text history entry is skipped (`InboundOutcome.SkippedHistory`) because its content is unparsed JSON.
  - Set `NX_ZALO_LOG_CONTENT_SHAPES=1` (default off) to log only the message type, action and JSON property names of unclassified content, to learn real shapes from a live account.
- The listener periodically re-requests recent messages (`HistorySyncInterval`, default 30 s) and after reconnect, so **duplicates are normal**.

## Media re-hosting (prompt 18)

Provider media is re-hosted in Nx's private S3 bucket by the connector; the Host never reaches Zalo and clients never see a Zalo URL (they expire and carry tokens).

- **Inbound payload `V = 2`** (`ZaloInboundPayload` in `Nx.Infrastructure.Omnichannel`): `Attachments[]` entries are `(ObjectId, FileName, ContentType, SizeBytes, Type)` with **no `Url`** (the field is omitted). A failed download or upload keeps the entry with `ObjectId = Guid.Empty` and the `Type`, and the Host shows the `[msgType]` placeholder. The Host accepts `V = 1` and `V = 2`; for `V = 2` it verifies the object exists in the organization as committed `OmniMedia` before setting the message attachment fields (a foreign or missing id leaves the placeholder). Body is the text, or empty for pure media.
- **Order and backpressure:** media work runs in the per-account message consumer (bounded channel, one reader), so message order per account and thread is preserved and the Zalo.Net listener thread does no I/O. Avatar checks run on their own bounded channel (capacity 64, drop when full).
- **Download guard** (`ZaloMediaDownloader`): HTTPS only; the host must equal or be a subdomain of an entry of `NX_ZALO_MEDIA_HOST_SUFFIXES` (default `zadn.vn,zdn.vn,zalo.me,zaloapp.com`), checked on every redirect hop (manual redirects, max 3); every resolved address must be public (RFC1918, loopback, link-local, CGNAT, unique-local, multicast are refused) both before the request and again at connect time; body streamed under `NX_ZALO_MEDIA_MAX_BYTES` (default 25 MB); 30 s timeout. The content type is sniffed from magic bytes (image, video, audio, PDF; otherwise `application/octet-stream`); the provider's declared type is ignored.
- **Storage:** object key `<organization:N>/omni-media/<objectId:N>` from `StorageDomainPolicy.BuildObjectKey` (purpose `OmniMedia = 5`), written with AWSSDK.S3 (`NX_S3_*`, optional `NX_S3_SSE`), then a committed `storage_object` row with `uploader_id NULL` (the baseline relaxes `uploader_id` only for purpose 5). Media is uploaded before the inbound event insert; a deduped insert may leave an orphan object, never two messages.
- **Avatars:** on first sight of a contact and then at most every 7 days the connector calls `GetUserInfoAsync`, hashes the avatar URL **path** (SHA-256; the query changes per request) and compares it with `omni_contact.avatar_source_hash`; only a changed hash is downloaded, uploaded and linked with `SetContactAvatarAsync`. A group's avatar comes from the cached `GetAllGroupsAsync` list (no extra provider call), is looked up by `group:<thread id>`, re-hosted by the same pipeline, and rechecked weekly or as soon as the URL path changes.
- **Outbound:** an agent reply may carry `AttachmentObjectId` (committed room-less `ChatAttachment` or `OmniMedia` of the organization, image or PDF; video and audio are not sendable because Zalo.Net has no such call; a PDF cannot carry a caption); the body is the caption of an image. The connector reads the object from S3 (`GetOutboundAttachmentAsync`, at most 25 MB), re-sniffs the bytes (mismatch fails `attachment_content_mismatch`) and sends it with `SendAttachmentAsync` under a file name whose extension is forced from the sniffed type (Zalo.Net routes photo versus file by extension); other content types fail `attachment_kind_not_supported`, a PDF with text fails `attachment_caption_not_supported`, a missing bucket configuration fails `media_not_configured`. Internal notes never carry media.
- **Kind rules and caps (inbound):** `chat.photo`/`chat.gif` -> image, `chat.video.msg` -> video, `chat.voice` -> audio, `share.file` -> document; any other type is never downloaded. The downloader uses the full `MediaSniffer`, and the rehoster then checks the SNIFFED type against the kind (image/avatar need `image/*`, video `video/*`, audio `audio/*` or MP4, document accepts anything and stores unknown bytes as `application/octet-stream`). A mismatch or an oversize body keeps the placeholder (`ObjectId = Guid.Empty`, nothing stored). Caps: video 50 MiB, everything else `NX_ZALO_MEDIA_MAX_BYTES` (default 25 MiB, at most 50 MiB). Downloads run one at a time.
- **Download authorization:** `OmniMedia` needs `omnichannel.conversation.read` and visibility of a conversation that references the object (message attachment) or whose contact has it as avatar; `RequestObjectUpload` with `OmniMedia` is refused.
- **Privacy:** logs carry ids, sizes, content types and failure codes only — never URLs, file names or captions.

## Message actions: quote, reactions, seen (prompt 19; agent recall re-added in prompt 296 as a connector command)

Verified against Zalo.Net 1.1.0 (`IZaloSessionApi` seam in the connector; Host/Zalo flow through PostgreSQL only).

- **Quote.** `SendQuoteMessageAsync` returns only a message id (`Task<string>`), so a quote send stores no `CliMsgId`. The account's own echo (`IsSelf`) of that message carries it and **back-fills** `provider_cli_message_id` on replay; until then the message can be neither quoted nor reacted to. Quotes are text-only: a reply with an attachment and a quote is refused (`Invalid`; the connector fails such a job with `quote_attachment_not_supported`). The quoted message must be in the same conversation, not a note, not recalled, and have both provider ids. The excerpt handed to the connector is at most 200 characters and is never logged.
- **Agent recall: connector command.** `RecallChannelMessage` (`0x4065`) makes `MessageActionService` queue one `omni_connector_command` of kind 12 (`Recall`, 60 s expiry) whose payload carries provider ids only (`threadId`, `msgId`, `cliMsgId`, `kind`; never text). Recall also covers group conversations (prompt 320). The Zalo connector calls `UndoMessageAsync` once (at-most-once, never retried; a timeout may have reached Zalo, and the message then stays un-recalled in Nx) and on success marks the row recalled by provider id, which fans out through the existing delivery trigger. `OutboundRecallPolicy` (Domain) decides: Zalo only, own agent-sent messages (or `omnichannel.conversation.assign`), delivered with both provider ids, within a conservative 24 h Nx pre-check; Zalo's server stays the authority and a refusal ends the command as `provider_error`. Messages typed on the phone (no sender) and quote-replies whose cli id is not yet back-filled are not recallable. Failure is silent to the agent in v1. No `outbound_job` kind and no migration.
- **Reactions.** `AddReactionAsync(...)`; mapping `Reaction` → `ZaloReactionType`: Like→`Like`, Heart→`Heart`, Haha→`Haha`, Wow→`Wow`, Cry→`Cry`, Angry→`Angry`. `Reaction.None` is refused: Zalo.Net exposes **no way to remove a reaction**. The agent reaction is stored after the provider call succeeds.
- **Customer recall / reaction events: not surfaced.** Zalo.Net raises `MessageReceived` and `StatusChanged` only; there is no undo or reaction event, so the connector emits no recall/reaction payloads. The Host already accepts inbound payload **V3** (`Kind` = `message` | `recall` | `reaction`, `TargetMsgId`, `Reaction`) and applies customer recalls/reactions by provider id, ready for when the library surfaces them.
- **Typing.** Not sent: the agent-typing packet and the connector typing command were retired in prompt 186 (no client sender). Seen stays an ephemeral `omni_connector_command` (kind 11, `expires_at = now + 10 s`, never retried).
- **Seen.** Instance `SendSeenV2Async`, also an ephemeral command (kind 11): enqueued only when `MarkConversationRead` advances past an inbound message **and** the caller is an assignee or holds the assign permission (a supervisor browsing never marks messages seen), at most once per 5 s per conversation, targeting the latest inbound provider id. Seen also covers a group conversation (prompt 342), sent with the group thread type under the same conditions. Never sent on inbound receipt.

## Account lifecycle

```text
connect: admin starts via Nalix packet (`OmnichannelOpCode` in `contracts/Nx.Contracts.Omnichannel`) → `Nx.Host` enqueues connect job in PostgreSQL outbox + `NOTIFY` → `satellites/Nx.Connector.Zalo` runs BeginConnect = StartQrLoginAsync and writes QR state back → `Nx.Host` pushes QR to client (via Nalix `SendAsync`)
         → poll until Connected → ConsumePendingMaterial → encrypt+persist → LoginWithSessionAsync
         → verify uid not already connected in this organization (and warn if connected in another organization: TBD policy)
         → state active → RunWithReconnectAsync loop
running: StatusChanged Reconnecting/Disconnected → degraded (auto-recovers)
         SessionExpired (WS close 3003 / auth error codes) → needs_relogin
         DuplicateConnection (WS close 3000: same account opened Zalo Web elsewhere) → needs_relogin + hint "close Zalo Web / other tools"
relogin: same QR flow; on success compare uid == stored uid (refuse silent account swap) → Backfill since last seen into `omni_inbound_event`
```

- **Backfill passes (`ZaloBackfillCoordinator`).** History backfill runs once after a QR login (`backfill = true`) and again on every listener reconnect edge (`Disconnected`/`Reconnecting` followed by `Connected`; the initial `Connected` triggers nothing). Bounds live in `ZaloBackfillPolicy`: 72 h lookback, at most 200 events per pass (newest kept), a pass waits while more than 512 live messages are queued (re-checked every 60 s, at most 5 times), one transient retry after 60 s, and a block (`ZaloApiException`, HTTP 403/429) backs off 2, 4, 8, 16, 30, 30 ... minutes. One pass per account at a time: an edge during a pass is coalesced into it. A per-thread in-memory watermark (advanced by live and backfilled messages) skips what was already stored; after a process restart it is empty and the unique-key dedupe covers the overlap. The direct pass stays 1-1; after it, groups seen live by the running runtime (at most 10, newest activity first, 64 tracked in memory) get one `GetGroupHistoryAsync` call each (50 entries, 72 h, spaced 2 s, queue-gated); only HTTP 429 backs off (2/4/8/16/30 min, one retry per group, a second 429 ends the group phase) and any other failure skips that group. Same mapper, same `"msg:" + MsgId` dedupe; no group list scan, no `GetCloudMessagesAsync` paging, nothing for groups never seen live since process start; a provider-side "load older" remains out of scope. Every entry goes through `ZaloInboundMapper`, never straight to the store.

- One live listener per Zalo uid **globally** in `satellites/Nx.Connector.Zalo`; refuse a second connection for the same uid (it would kick the first with `DuplicateConnection`).
- Do not auto-loop re-login: QR needs a human with the phone. Notify organization admins; keep inbound history intact.
- Proxy: `ZaloWebClient(IWebProxy? proxy)` supports per-account proxies. TBD whether Nx offers per-account egress IPs (may reduce correlated bans in SaaS where many accounts share a satellite egress IP).
- Persist `last_event_at`, `last_status`, `last_status_reason` (safe text) per account for the admin UI.
- Ban/lock detection: not a distinct status in Zalo.Net; treat repeated `SessionExpired` immediately after successful re-login, or send failures with auth codes, as "possibly restricted" and surface it. TBD: map specific `ZaloApiException.Code` values once observed.

## Re-login (prompt 32)

- `StartZaloQrLogin.ChannelAccountId` targets one account; `Guid.Empty` is an untargeted scan. An unknown, foreign or non-Zalo id is `NotFound` and queues nothing.
- A targeted scan and an untargeted scan of a uid that already has a row in the organization both restore **the same** `omni_channel_account` row (conversations stay attached, one row per uid per organization, state `Connecting`, runtime restarted with backfill). Never create a second row for a known uid.
- A targeted scan of a different uid ends `ZaloQrLoginStatus.AccountMismatch` (`account_mismatch` / `uid_mismatch`) and changes nothing: no material, uid, state or runtime.
- A runtime that ends itself is removed from `ZaloRuntimeRegistry` and its uid lease is released once. The sweep restarts unmanaged `Active` / `Degraded` / `Connecting` accounts and fails the pending jobs (`account_not_active`) of unmanaged `NeedsRelogin` / `Disabled` accounts; it never drains an account that another replica may own.
- A reply leaves only through the Zalo account of its conversation (`channel_account_id` of the locked conversation row), never through another account's session.
- Agents get no reason: `ChannelAccountWire.StateReason` and `LastConnectedAtUnixMs` are redacted unless the caller holds `omnichannel.channel_account.manage`, in `ListChannelAccountsReply` and in `ChannelAccountStatusChangedEvent` (managers receive a second, full event through the `omni-acct-mgr:` group). The app shows a neutral "cannot send" line to agents and the re-login notice to managers only.

## Scope policy (owner decision 2026-12-20)

**Allowed** (each as its own later prompt, always agent-initiated and rate-limited per channel account):

- Zalo group chat: receive and reply in groups the connected account already belongs to, and show the members and participants. No group administration.
- Friend requests and find-by-phone: manual and agent-initiated only, one at a time, with a per-channel-account daily cap and a per-contact cooldown (values are left to the implementing prompt). The phone number is never logged.
- Conversation pin, mute and label sync: **default OFF**, enabled per channel account only after it is verified on a real account.

**Still forbidden:** bulk or marketing messaging, bots or auto-replies, contact-list scraping, bulk phone-lookup sweeps, and group administration (create, rename, add or remove members, change roles, disband).

**Risk:** each allowed capability raises the chance that Zalo restricts or locks the personal account (unofficial client, see the ToS section below) and handles personal data of third parties (Vietnam PDP Law 91/2025 + Decree 356/2025). The caps, cooldowns and default-OFF sync flags are therefore mandatory, not tuning. Phone numbers, member names and message text never appear in logs, push payloads or audit payloads; list views mask them by default; PDP export/erase must cover them.

**Implementation status: group receive is implemented (prompt 313).** A group frame becomes a group conversation (`omni_conversation.kind = 1`) whose contact is the group itself (identity key `group:<thread id>`); each message carries the provider sender id and display name, and a sender is never turned into a contact (no phone detection, no rename, no merge). The group title and member count come from the connector's `GetAllGroupsAsync` list, cached per account with a 30-minute refresh and a 5-minute failure backoff (never per message). Groups are never auto-distributed or escalated, group history is caught up after a reconnect only for groups seen live (see Backfill passes), and no group push is written. **Group reply is implemented (prompt 319):** text, image/PDF attachment, quote-reply and agent reaction are accepted for a group conversation when the channel's `ChannelCapabilitiesTable` row has `Groups` (Facebook stays refused, no platform branch). The decision is `ConversationOutboundPolicy.AcceptsAgentOutbound(kind, capabilities, action)`; the connector addresses a group with the group thread type through `ZaloThreadTypes.ForKind` into a required `threadType` parameter of `IZaloSessionApi`. A group quote carries the quoted member's own provider id (`omni_message.sender_provider_user_id`), not the group id. One job addresses exactly one conversation; per-account pacing is unchanged. Group mentions are out of scope. **Group recall is implemented (prompt 320):** the recall connector command payload carries `kind` (absent = direct, never group), the Host accepts recall for a group when the `ChannelCapabilitiesTable` row has `Groups` and the existing own-message / delivered / 24 h rules hold, and the connector calls `UndoMessageAsync` with the group thread type via `ZaloThreadTypes.ForKind`. **Group seen is implemented (prompt 342):** the Host enqueues the seen command for a group under the same conditions as a direct one, the connector sends it with the group thread type via `ZaloThreadTypes.ForKind`, there is no per-account setting, and a group read receipt is visible to every member; an undefined kind still fails `group_not_supported`. **Group avatar is implemented (prompt 346).** **Follow-ups, not implemented yet:** outbound `@member` mentions, participants list, client enablement (prompt after 318), and PDP erase/export of group-sender data (required before sender names are shown to agents).

## ToS risk — mandatory UI and policy

Zalo.Net's own disclaimer: it is independent, not affiliated with or authorized by VNG/Zalo; operators are responsible for complying with Zalo's Terms. Using a personal account through an unofficial client can lead to the account being locked.

- Connect dialog: explicit warning text (Vietnamese + English), checkbox acknowledgement by an organization admin; persist `{admin_user_id, acknowledged_at, warning_version}`. Re-acknowledge when the warning text version changes.
- Inbox header badge on every Zalo personal inbox: "Unofficial connection — account may be restricted by Zalo".
- Recommend Zalo OA (when available) for high-volume use.
- Product limits: no broadcast or marketing messaging, no bots or auto-replies, no scraping or bulk phone lookup, no group administration; outbound is a reply to an existing thread, plus the manual, agent-initiated friend request / find-by-phone under a per-channel-account daily cap and a per-contact cooldown (requests are never automatic); conservative send rate.
- Self-host and SaaS have identical warnings; SaaS ToS must make the organization responsible for the accounts it connects.

## Friend requests (prompt 321)

- Manual and one at a time: find one user by phone, then send one friend request to the user that lookup found. Agent-initiated only; never bulk, never a sweep, never a retry.
- Wire: `0x4070` find, `0x4072` send, `0x4074` get (poll). Replies `0x4071` (shared by find, send and undo) and `0x4075`. `0x4073` is undo (see below). Result delivery is a poll, not a pushed event.
- Permission: `omnichannel.friend_request.send`, sensitive and explicit-only (not implied by `*` or `omnichannel.*`); held only by Owner and Administrator. Gating is capability-driven (`ChannelCapabilities.FriendRequests`); no code outside `ChannelCapabilitiesTable` names a platform.
- Kill switch: `NX_FRIEND_REQUEST_ENABLED` (default off) and `NX_FRIEND_REQUEST_DAILY_CAP` (default 30, range 1 to 100). Off returns `Unavailable` with `KillSwitchOff`.
- Limits: 24 h cooldown per contact, atomic per-account daily cap (advisory lock, count and insert in one transaction), and a block pause derived from persisted rows (2 min, 10 min, 30 min, 6 h).
- Privacy: the phone number exists only in the single command row; it is never logged, stored elsewhere, echoed or audited. Logs carry ids, a kind and a refusal code only. The request table stores no phone, greeting or display name.
- Provider failures are interpreted only in `ZaloFriendErrorMap`. Codes 216, 227, 1004 and 1005 are UNVERIFIED against a real account until verified.
- Still forbidden: friend list or recommendation sweeps, accepting or rejecting requests, and any list or reconcile call to discover sent requests.
- Expiry (Host-side, no connector needed): a command still unanswered after 60 s plus a 15 s grace is expired lazily on every find, send and get for that channel account, and for every channel account of every organization by each routing-worker sweep (so the phone retention bound holds even when nobody polls again) (`IChannelFriendRequestStore.ExpireStaleAsync`, same pattern as `ExpireStaleConnectorCommands`). In one transaction the row becomes `Failed` with error code `expired`, the connector command becomes `Expired` and its request payload (which carries the phone digits) is overwritten. An expired row still counts against the daily cap and the cooldown (fail-closed: the command may have reached Zalo).

### Undo (prompt 323)

- Manual, one request per call: `UndoChannelFriendRequest` (`0x4073`, ids only: `ChannelAccountId`, `SendRequestId`) replies with the shared `0x4071` and the result is polled with `0x4074` using the undo's own request id. No phone is involved.
- Same gates as send: `omnichannel.friend_request.send`, kill switch, `ChannelCapabilities.FriendRequests`, active account, persisted block pause. No new permission, flag, setting or reply.
- Any holder of the permission in the organization may undo a sent request of that channel account, not only the sender (shared company account, explicit-only permission, an undo reveals nothing). Only the member who started the undo can poll it.
- Only a `Sent` request of that account can be withdrawn; one undo may be in flight per request. A missing, foreign or non-`Sent` target is `NotFound` with refusal `UndoTargetMissing` (causes are not distinguished).
- The undo is its own row (kind 3). It never counts toward the lookup or send cap, and the daily cap and the 24 h per-contact cooldown are not refunded (the send row keeps its `created_at`).
- Success marks the undo row and the send row `Withdrawn` in one SQL statement (`CompleteUndoAsync`). Failure finishes only the undo row and leaves the request `Sent`, so the undo may be retried. A block-like failure pauses the account like a send. Expiry also covers undo commands (command kind 23); the send row stays `Sent`.
- `UndoFriendRequestAsync` is an instance call of `ZaloWebClient`. Zalo may refuse an undo for a request already accepted or rejected, which ends as `Failed`/`rejected` (UNVERIFIED on a real account, and checked only against the local Zalo.Net 1.1.0 source and the connector build). Migration `0028` widens the two CHECK constraints (kind 1..3, status 1..7).
