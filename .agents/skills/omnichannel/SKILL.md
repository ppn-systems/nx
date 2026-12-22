---
name: omnichannel
description: >-
  Use when designing, implementing, reviewing, or debugging Nx omnichannel: external
  customer conversations from Zalo personal accounts (via Zalo.Net) and Facebook Page
  Messenger, the first of several platforms, flowing into the agent inbox. Covers the
  multi-platform channel standard, Zalo groups, friend requests and find-by-phone,
  the channel adapter seam, channel account
  lifecycle (Zalo QR login/session expiry/re-login, Facebook Page tokens/webhooks/app
  review), inbound path (sidecar webhook staging, Zalo realtime listener), provider-id
  idempotency, contacts and Zalo+Facebook identity merge, conversation states,
  assignment and auto-distribution, tags, internal notes, quick replies, the 24-hour
  Messenger window, and the ToS risk of automating personal Zalo accounts. Not for
  internal organization chat (DM/channels/threads) — use the `chat-domain` skill for that.
---

# Omnichannel (Zalo personal + Facebook Messenger → agent inbox)

Root namespace `Nx`. Actual layout: contracts in `contracts/Nx.Contracts.Omnichannel` (`OmnichannelOpCode` `0x4000-0x4FFF`); domain, abstractions, application, infrastructure, handlers, and host in `server/Nx.{Domain,Abstractions,Application,Infrastructure,Handlers,Host}`; isolated channel satellites in `satellites/Nx.Connector.Zalo` (`Zalo.Net`), `satellites/Nx.Connector.Messenger` (Meta Graph API outbound), and `satellites/Nx.Sidecar` (HTTP only for inbound Facebook webhooks, file presign/S3 handoff and `GET /healthz`; server discovery is the Nalix WebSocket TOFU probe, not an HTTP document). Channel SDK types never leak past their satellite/adapter project.

## Non-negotiables

- **Organization isolation is absolute.** Every row (channel account, contact, conversation, message, tag, note, quick reply, staged event) carries `organization_id`; every query filters on it. A channel account belongs to exactly one organization; a provider identity (Zalo uid / Facebook PSID) is resolved only inside its channel account's organization. Never merge or look up contacts across organizations.
- **Nothing provider-specific above the connector seam.** Platform differences live in `ChannelCapabilitiesTable` and the connector capability interfaces. `reference/channel-adapter-contract.md` is the older sketch; the table and ports win where they differ.
- **Inbound is at-least-once; storage is exactly-once.** Dedupe on `(channel_account_id, provider_message_id)` with a unique index + `INSERT … ON CONFLICT DO NOTHING`. Every derived effect (contact upsert, conversation reopen, routing, push, unread counters) runs only when the insert actually created the row. Zalo.Net replays recent history on every reconnect and every `HistorySyncInterval` (30 s default); Facebook retries webhooks.
- **Stage before acknowledge.** The sidecar verifies `X-Hub-Signature-256` over the raw body, durably writes the event to the organization's staging table, then returns 200. No business logic in the sidecar; no 200 before the commit.
- **Internal notes never leave Nx.** Notes are a separate message kind that the outbound path cannot select. Enforce in the type system (outbound send accepts `OutboundMessage`, which has no note variant) and with a test.
- **Secrets at rest are encrypted.** Zalo `ZaloSessionMaterial` (cookies + `SecretKey` + IMEI) and Facebook Page access tokens are credentials: envelope-encrypt per organization, decrypt only inside the adapter, never log, never send to clients, never include in exports or audit payloads.
- **Media is re-hosted.** Provider CDN URLs (Zalo `ZaloAttachment.Url`, Messenger attachment `payload.url`) expire or leak identity; download server-side to the private S3 bucket and serve via presigned URLs only.
- **Respect the Messenger window.** Outbound to a PSID is allowed only within 24 h of the customer's last inbound message; after that only `HUMAN_AGENT` tag (≤ 7 days, human-typed replies only). Block in the composer *and* re-check on the server before calling the Send API.
- **Messenger inbound is staged by the Sidecar.** `satellites/Nx.Sidecar` serves `GET`/`POST /webhooks/facebook` (verify token handshake; `X-Hub-Signature-256` checked over the raw bytes before any parsing or database access), resolves the Page through `omni_channel_account_registry.external_account_uid` (filled by a trigger on `omni_channel_account`), and stages neutral `InboundEventPayload` rows keyed by `mid` into `omni_inbound_event` (unknown Page stages nothing).
- **One inbound payload, one applier.** Every connector (and the webhook staging for one) writes `InboundEventPayload` (`Nx.Infrastructure.Omnichannel`, `CurrentVersion = 4`; any other version is dead-lettered `unsupported_payload_version`). Producers put all platform knowledge into its neutral fields; `InboundEventApplier` in `server/Nx.Host/Omnichannel/` applies every platform the same way. `InboundNeutralityGuardTests` keeps platform names out of the Host and Infrastructure omnichannel folders, so a new platform adds no Host handler.
- **Zalo personal automation is a ToS risk and must be disclosed.** Show a non-dismissable warning when connecting a Zalo account and a persistent badge on Zalo inboxes. Require an organization-admin acknowledgement (stored with who/when/text version). Never auto-send bulk/marketing on Zalo personal; rate-limit outbound per account. See `reference/zalo-personal.md`.
- **No password login for Zalo.** Zalo.Net exposes `LoginByPasswordAsync`; Nx uses QR login only and never stores Zalo passwords.
- **App commands go over Nalix packets.** Inbox, assign, reply, tag, note, quick-reply, account-connect commands are Nalix handlers in `server/Nx.Handlers` (`[PacketHandler]`, `[PacketOpcode]`, `[PacketPermission]`, `[PacketEncryption]`). Omnichannel opcodes use `OmnichannelOpCode` (`0x4000-0x4FFF`) in `contracts/Nx.Contracts.Omnichannel`; standard write acknowledgements return `MutationResult` (`SharedOpCode.MutationResult = 0x7F00`, `OpStatus : byte`). Server pushes to agents use unsolicited `SendAsync`/hub fan-out, never `ReplyAsync`.

## Multi-platform standard

Zalo personal and Facebook Page Messenger are the first channels, not the last. Every platform follows these rules:

- **(a)** One compiled capability table in `contracts/Nx.Contracts.Omnichannel` (`ChannelCapabilitiesTable`) is the only place that names a platform; Domain, Application, Handlers, Host and every client must never branch on `ChannelKind` outside it.
- **(b)** Each platform is its own isolated connector satellite built on the shared runtime `satellites/Nx.Satellites.Runtime` (`IChannelConnector` plus optional capability interfaces resolved by interface cast inside the connector process); the runtime names no provider and no connector references another connector or Host.
- **(c)** A new platform changes only: one table row, one `satellites/Nx.Connector.<Platform>` project on the shared runtime, one subclass of the shared outbound delivery contract test, and zero changes to the `omni_inbound_event` / outbound tables.
- **(d)** A new platform that needs an inbound webhook requires an explicit owner amendment of the `Nx.Sidecar` list in `AGENTS.md` (today Facebook only); nobody may add one by implication.

### Adding a platform

1. Owner confirms scope in `AGENTS.md` (an inbound webhook platform needs an explicit owner amendment of the `Nx.Sidecar` list in `AGENTS.md` first; do not pre-authorise).
2. Add the `ChannelKind` value and one class under `contracts/Nx.Contracts.Omnichannel/Capabilities/Platforms/` holding its row and limits; list it in `ChannelCapabilitiesTable`. A platform linked by access token (`AccountLinking.AccessToken`, with its `ExternalAccountIdFormat`) needs no server code: `AccessTokenAccountService` connects it, and the portal needs one `ChannelPresentationTable` row with its texts.
3. Add `satellites/Nx.Connector.<Platform>` on `Nx.Satellites.Runtime`, implement `IChannelConnector` and only the capability interfaces the platform really has.
4. Add a subclass of the shared outbound delivery contract test.
5. No new inbound/outbound tables and no provider type outside the connector.
6. Add the connector to `ci.yml` `aot-publish`, the Dockerfile and `deploy/` only in a prompt that declares those paths.

## Decisions (with rationale)

| Decision | Rationale |
| :--- | :--- |
| `satellites/Nx.Connector.Zalo` runs as an isolated satellite process (one `ZaloWebClient` + listener per channel account), communicating with `Nx.Host` via PostgreSQL inbox/outbox tables + `LISTEN/NOTIFY` (+ periodic sweep) | Isolates `Zalo.Net` WebSocket/session runtime from `Nx.Host`; Zalo has no webhook, and Postgres inbox/outbox is durable without adding a broker. |
| Facebook webhooks land on `satellites/Nx.Sidecar`, staged in Postgres, consumed by `Nx.Host` via `LISTEN/NOTIFY` + periodic sweep; outbound Meta Graph API runs in `satellites/Nx.Connector.Messenger` | Meta needs public HTTPS + fast 200 on `Nx.Sidecar`; isolating Graph API outbound in `Nx.Connector.Messenger` keeps provider HTTP clients out of `Nx.Host`. |
| Conversation = (channel account, provider thread); a new conversation is not created per "session" — resolved ones reopen | Keeps one continuous history per customer thread; matches Chatwoot's reopen-on-reply. |
| States: `open`, `pending`, `resolved` (+ `snoozed`, TBD whether in v1) | `pending` = awaiting customer; agent load counts only conversations whose customer message is unanswered (`waiting_since` set), whatever the state; `snoozed` would add a wake-at timer. |
| Contact is organization-scoped; channel identities hang off it; merge is explicit (agent/admin) or rule-based on verified phone | Auto-merging by display name is wrong too often; merges must be reversible-by-audit. |
| Routing modes per inbox: `manual`, `round_robin`, `load_balanced` | Covers Rocket.Chat Load Rotation/Load Balancing and Chatwoot round-robin + capacity. |
| Only human agents send on Zalo personal; no bots/auto-replies, no bulk or marketing | Minimises ban risk and ToS exposure. TBD: allow opt-in greeting auto-reply later. |
| Zalo group chat is in scope for receive/reply/members (owner decision 2026-12-20); group administration is not | Groups the account already belongs to are part of real customer threads; administering groups adds ban risk and no support value. |

## Zalo feature scope (owner decision 2026-12-20)

The owner was told these features carry Zalo account-ban and PDP risk and accepted it. Each ships as its own later prompt that adds its own packets, handlers and client use.

**Allowed**

| Feature | Rules |
| :--- | :--- |
| Group chat | Receive, reply and see participants in groups the connected account already belongs to |
| Friend request and find-by-phone | Manual, one target per agent action; per-account daily cap and per-target cooldown enforced server-side and recorded in an audit row with ids only; no phone numbers in logs; no UI that accepts a list |
| Conversation pin/mute/labels sync | Default off; a per-account switch; enabled only after verification on a real account, recorded in the prompt that ships it |

**Still forbidden**

| Item |
| :--- |
| Bulk or marketing messaging |
| Bots and auto-replies |
| Contact-list scraping or import from the phone book |
| Bulk or iterating phone lookups, including by number ranges |
| Group administration (create, rename, add or remove members, change roles) |
| Zalo password login; `UpdateProfileAsync` |

**Risk and PDP**

| Topic | Rule |
| :--- | :--- |
| Ban risk | The ToS warning and organization-admin acknowledgement in the Non-negotiables apply to every one of these features |
| Acknowledgement text | The prompt that ships the first such feature must bump the acknowledgement text version |
| PDP | Erase/export must cover group member and phone data; no phone number, member name or message text in logs, push or audit payloads |

See `reference/zalo-personal.md` for the Zalo.Net API surface, media re-hosting, message actions, backfill, and matching scope policy. Where any older detail differs, this `SKILL.md` and `AGENTS.md` win until `reference/zalo-personal.md` is updated.

## Inbound path (summary)

1. **Facebook:** `POST /webhooks/facebook` on `satellites/Nx.Sidecar` → constant-time HMAC-SHA256 check of raw body with App Secret → resolve `entry[].id` (Page id) to channel account/organization → insert raw event into PostgreSQL inbox/staging table (`omni_inbound_event`, unique on provider event key) → `NOTIFY` → 200. `Nx.Host` worker claims rows (`FOR UPDATE SKIP LOCKED`, plus periodic fallback sweep), normalizes, and applies the idempotent pipeline.
2. **Zalo:** `MessageReceived` event on the account's `ZaloWebClient` in `satellites/Nx.Connector.Zalo` → satellite normalizes `ZaloMessageEvent` and writes to `omni_inbound_event` + `NOTIFY` → `Nx.Host` worker claims rows (+ periodic sweep) and runs the same idempotent pipeline. `IsSelf == true` messages are recorded as outbound "sent from phone" (not re-sent).
3. **Pipeline (one transaction in `Nx.Host`):** insert message (dedupe) → upsert channel identity/contact → find-or-reopen conversation → enqueue routing → commit → push to subscribed agents (no message text in mobile push).
4. **Outbound:** `Nx.Host` persists outbound jobs to the PostgreSQL outbox table + `NOTIFY` → `satellites/Nx.Connector.Zalo` / `satellites/Nx.Connector.Messenger` claim (+ periodic sweep) and send via provider APIs.

Detail: `reference/inbound-pipeline-and-idempotency.md`.

## Channel account lifecycle (summary)

States: `connecting` → `active` ↔ `degraded` (transient disconnect/backoff) → `needs_relogin` (Zalo `SessionExpired`/`DuplicateConnection`, Facebook token invalid/permission revoked/webhook unsubscribed) → `disabled` (admin). `needs_relogin` notifies organization admins in-app and stops outbound with a clear composer error; inbound history gap is backfilled after re-login (Zalo `GetLastMessagesAsync`, idempotent). Detail in the per-channel references.

## Anti-patterns

- Reacting to provider events before the dedupe insert committed (duplicate routing, double unread, duplicate notes — Zalo.Net's own sample store hit "hundreds of duplicated derived rows" from replay).
- Verifying the Meta signature against re-serialized JSON, or with `==` instead of `CryptographicOperations.FixedTimeEquals`.
- Doing Graph API calls, media downloads, or DB lookups beyond routing inside the webhook request.
- Treating a PSID as a global Facebook user id (it is Page-scoped) or a Zalo uid as stable across Nx organizations.
- Auto-merging contacts by name/avatar; merging across organizations; merging without an audit row.
- Letting the composer send to Messenger outside the window "and seeing what Meta says" — repeated policy errors can restrict the Page.
- Putting customer message text, contact names, or phone numbers in FCM/APNs payloads or logs.
- Storing Zalo session material or Page tokens in plaintext, in client state, or in config files.
- Assigning to agents who are offline/away or at capacity; counting answered conversations (`waiting_since` null) toward load.
- Reusing internal-chat message tables/permissions for customer conversations without the omnichannel ACL (agents see only inboxes they are members of; supervisors see all in organization).
- Reflection-based JSON for Meta payloads — use `System.Text.Json` source-generated contexts (Native AOT).

## Legal (Vietnam PDPL 91/2025 + Decree 356/2025)

Customer contacts are personal data processed by the organization (controller) with Nx as processor (SaaS) — TBD: confirm roles with counsel. Keep retention per organization policy, support export/delete of a contact (including channel identities, media objects, staged raw events), and log agent access to contact profiles. Zalo phone numbers are sensitive enough to mask in list views by default.

## Detail reference — load when needed

| Trigger | Reference file |
| :--- | :--- |
| Defining/implementing `IChannelAdapter`, normalized message/status/media records, capability flags | `reference/channel-adapter-contract.md` |
| Zalo.Net API surface, QR login, session material, listener/reconnect, ban/expiry, ToS UI | `reference/zalo-personal.md` |
| Messenger webhook verify/signature, Page tokens, permissions/app review, 24 h window, tags, echoes, delivery/read | `reference/facebook-messenger.md` |
| Sidecar staging table, worker claim loop, dedupe keys, ordering, backfill, failure handling | `reference/inbound-pipeline-and-idempotency.md` |
| Contact model, channel identities, merge/unmerge rules | `reference/contacts-and-merge.md` |
| Conversation states, assignment, round-robin/load-based routing, availability, tags, notes, quick replies | `reference/routing-and-inbox.md` |

## Open TBDs

- TBD: SaaS sidecar topology — one global Facebook webhook receiver routing Page id → organization shard, vs. per-shard receivers (Meta allows one callback URL per app).
- TBD: Self-host Facebook — customer brings its own Meta app (own App Review) vs. relaying via the SaaS app.
- TBD: Zalo OA adapter (later); keep the seam generic enough.
- TBD: CSAT, SLA timers, and business hours — out of v1; bot/auto-reply — still forbidden unless an ADR approves it.
