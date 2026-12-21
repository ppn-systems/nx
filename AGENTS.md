# Nx — Agent Instructions

Nx is an internal-team chat and omnichannel inbox platform built on **Nalix** and **Avalonia UI**.

## Locked Architecture Decisions

- **Realtime core:** **Nalix over WebSocket (`/ws/`)** is the sole realtime/command transport (`MapWebSocket<DefaultProtocol>()` on `server/Nx.Host`, `WebSocketSession` wrapped by `SocketSession` in `client/Nx.Socket`) with Nalix built-in SSH-style TOFU key pinning (`AllowTofu = true` + `PersistTofuKey = false` on first unknown host probe -> user confirms server X25519 public key -> `AllowTofu = false` pinned thereafter). Keep Nalix networking/runtime server packages (`Nalix.Hosting`, `Nalix.Network`, `Nalix.Runtime`) in `server/Nx.Handlers` and `server/Nx.Host`, and `Nalix.SDK` in `client/Nx.Socket`; zero-dependency `Nalix.Abstractions` (`PermissionLevel`) and `contracts/Nx.Contracts.*` enums are used directly across `server/` and `ui/` without duplicate wrapper enums.
- **Satellites (`satellites/`):**
  - `satellites/Nx.Sidecar` is the only HTTP/ASP.NET Core (`PublishAot=true`) surface, allowed **only** for:
    1. Inbound Facebook Messenger webhooks (`X-Hub-Signature-256` verified)
    2. File upload/download presign / S3 handoff
    3. Health/readiness (`GET /healthz`)
    No other HTTP/REST endpoints; server discovery uses direct Nalix WebSocket TOFU (`ServerProbeClient`), and all application commands travel over Nalix packets.
  - `satellites/Nx.Connector.Zalo` (`Zalo.Net`) and `satellites/Nx.Connector.Messenger` (Meta Graph API outbound) run as isolated satellite processes communicating with `Nx.Host` via PostgreSQL inbox/outbox tables + `LISTEN/NOTIFY` (+ periodic fallback sweep).
  - `satellites/Nx.FCM` (push delivery via FCM for Android/iOS, APNs for macOS, WNS for Windows; outbound HTTPS only, no listener) runs as an isolated satellite process communicating with `Nx.Host` only through PostgreSQL (`notification_outbox` + `LISTEN/NOTIFY` on `nx_push`, + periodic sweep).
- **Wire protocol:** `WireProtocol.Version` (`ushort`) in `Nx.Contracts.Common`, compared for **exact equality (`==`)** via `C2S/WireHello` (`0x7F01`) and `S2C/WireHelloReply` (`0x7F02`) before any other app opcode.
- **Runtime & AOT:** .NET 10, **Native AOT** and trimming-safe on server and satellites (`PublishAot=true`, warnings as errors). Source generators only — no reflection serializers, no EF Core. Server projects (`server/`) strictly forbid `System.Security.Cryptography` and use Nalix cryptography (`Nalix.Codec.Security.Hashing.Pbkdf2`, `Keccak256`, `Csprng`, `BitwiseOperations.FixedTimeEquals`, `MemorySecurity.ZeroMemory`).
- **Data & storage:** **PostgreSQL** via **Npgsql + hand-written SQL with hand-written `NpgsqlDataReader` mappers (no Dapper, no ORM)**. Object storage via **S3-compatible** private buckets (Cloudflare R2 for SaaS, SeaweedFS/disk for self-host) with short-lived presigned URLs.
- **Topology & scaling:** SaaS (shared cluster, sharded so **one organization lives entirely on one node**) + self-host (single-node Docker Compose). No Redis/Valkey backplane in v1; keep a clean seam for one if a single organization outgrows a node.
- **Tenancy, Auth & RBAC:** Strict **per-organization isolation** (`organization_id` in every table and every query, fail-closed). No cross-organization messaging or cross-organization friending; personal contacts, friend requests, group invitations, and stranger-DM classification are strictly intra-organization (scoped by `organization_id`). **Standalone authentication** (no external tenant registry, no OIDC): Organizations are created via `ServerBootstrapService` / System Admin, and member accounts MUST be pre-provisioned by Organization Admins before signing in via **Email + Password (Nalix PBKDF2-HMAC-SHA512)** (no self sign-up, no domain auto-creation). **2-tier RBAC:** Nalix `PermissionLevel` + PostgreSQL `organization_role`/`member_role` with `CompiledRole` O(1) evaluation, custom roles with strict `Priority` anti-escalation, and explicit-only `compliance.oversee.read`.
- **Clients:** **Avalonia 12** for Windows, macOS, Android, and iOS (the chat client has no Browser WASM head), sharing `ui/Nx.UI.{Core,Storage,ViewModels,Components}`, `client/Nx.{Socket,Client.Sessions}`, and `app/Nx.Shell` (plus `ui/Nx.UI.Showcase`, referenced only by `app/Nx.Desktop` and tests) with platform heads `app/Nx.{Desktop,Android,iOS}`. Standard `.resx` localization (`vi-VN` default + `en-US` in `Strings.resx` / `Strings.en.resx`), Vietnamese IME (Telex/VNI), and unaccented Vietnamese search are first-class requirements. Never prefix C# type names with `Nx`.
- **Admin portal (`wasm/`):** **Blazor WebAssembly** static site for organization administration only (accounts, roles and permissions, device sessions, audit log, channel-account setup). It talks to `Nx.Host` only through `client/Nx.Socket` over `wss://` with the server X25519 key either pinned in its configuration (`Server:PublicKeyHex`, optional, takes precedence) or, when that is absent, confirmed by the user through the same TOFU flow as the Avalonia app (warning, probe with `AllowTofu = true` + `PersistTofuKey = false` through `ServerProbeClient`, the same fingerprint format, user confirmation, then pinned `AllowTofu = false`); a confirmed key is kept in browser storage keyed by server and a later change is a hard mismatch error, never a new prompt unless the user explicitly forgets the server. It never hosts chat or inbox screens, adds no HTTP endpoint to any server process, and stores no password or message text in browser storage. The user may type any `wss://` server domain; the address goes through the shared `ServerEndpointNormalizer`, the CSP allows `connect-src 'self' wss:` (production) with `ws://localhost:*` only in development, and the session vault and trusted key are keyed per server.
- **v1 Scope:**
  - **Internal chat:** 1-1 DM, public (organization-wide) & private channels, inline quote-replies (`ReplyToMessageId`, Zalo/Telegram style), emoji reactions, edit/recall, read receipts & typing, `@user`/`@all` mentions, files/images/video, search, pins, drafts, auto-groups (class/campus/team), read-only audited "oversee" mode. Uses `Guid` (`Guid.CreateVersion7()`) primary keys, monotonic per-room `long RoomSeq`, and individual per-verb write packets.
  - **Omnichannel:** Zalo personal (`Zalo.Net`) and Facebook Page Messenger (messages only; no FB comments, Instagram, or Zalo OA in v1) are the first channels, not the last; further platforms follow the multi-platform standard below. Features: assign, auto-distribution (round-robin / load-based), tags, internal notes, quick replies, unified contact merge.
  - **Multi-platform standard:** (a) one compiled capability table in `contracts/Nx.Contracts.Omnichannel` (`ChannelCapabilitiesTable`, introduced by prompt 301) is the only place that names a platform; Domain, Application, Handlers, Host and every client must never branch on `ChannelKind` outside it. (b) Each platform is its own isolated connector satellite built on the shared runtime `satellites/Nx.Satellites.Runtime` (`IChannelConnector` plus optional capability interfaces resolved by interface cast inside the connector process, introduced by prompt 302); the runtime names no provider and no connector references another connector or Host. (c) A new platform changes only: one table row, one `satellites/Nx.Connector.<Platform>` project on the shared runtime, one subclass of the shared outbound delivery contract test, and zero changes to the `omni_inbound_event` / outbound tables. (d) A new platform that needs an inbound webhook requires an explicit owner amendment of the `Nx.Sidecar` list above (today Facebook only); nobody may add one by implication.
  - **Zalo personal scope (owner decision 2026-12-20):** allowed, each as its own later prompt and always agent-initiated and per-account rate-limited: Zalo group chat (receive and reply in groups the connected account already belongs to; see the participants), friend requests and find-by-phone (manual, one at a time, per-account daily caps and cooldowns, never bulk or scanning), and conversation pin/mute/labels sync (default off, enabled per account only after it is verified on a real account). Still forbidden: bulk or marketing messaging, bots and auto-replies, contact-list scraping, bulk phone-lookup sweeps, and group administration (create, rename, add or remove members, change roles). These features carry Zalo account-ban risk and Vietnam PDP exposure: phone numbers and group member data are personal data, so no phone number, member name or message text may appear in logs, push payloads or audit payloads, list views mask them by default, and PDP export/erase must cover them.
  - **Security & privacy:** Encrypt in transit (Nalix X25519 + ChaCha20-Poly1305 / TLS) and at rest; **no E2EE**; push payloads (FCM/APNs/desktop) never contain message text; comply with Vietnam PDP Law 91/2025 + Decree 356/2025.

## Repository Layout

There is `Nx.sln` at root containing production projects only (no `tests/`), plus per-folder `.slnx` solutions (`contracts/Nx.Contracts.slnx`, `server/Nx.Host.slnx`, `satellites/Nx.Satellites.slnx`, `ui/Nx.UI.slnx`, `app/Nx.Desktop.slnx`, `app/Nx.Mobile.slnx`, `wasm/Nx.Web.slnx`, and `tests/Nx.Tests.slnx`) for scoped builds and IDE loading.

- `contracts/`: `Nx.Contracts.{Common,Identity,Chat,Omnichannel,Storage}`
- `server/`: `Nx.{Domain,Abstractions,Application,Infrastructure,Handlers,Host}`
- `satellites/`: `Nx.{Sidecar,Connector.Zalo,Connector.Messenger,FCM,Satellites.Http,Satellites.Media,Satellites.Runtime}`
- `ui/`: `Nx.UI.{Core,Storage,Showcase,ViewModels,Components}`
- `client/`: `Nx.{Socket,Client.Sessions}`
- `app/`: `Nx.{Shell,Desktop,Android,iOS}`
- `wasm/`: `Nx.Web`, `Nx.Web.ViewModels`
- `tests/`: `architecture/Nx.Architecture.Tests`, `contracts/Nx.Contracts.Tests`, `server/Nx.{Application,Host}.Tests`, `server/Nx.Server.TestDoubles` and `satellites/Nx.Satellites.TestDoubles` (shared fakes, not test projects), `satellites/Nx.{Sidecar,Connector.Zalo,Connector.Messenger,FCM,Satellites.Http,Satellites.Media,Satellites.Runtime}.Tests`, `deploy/*.test.sh` (shell tests), `client/Nx.{Socket,Client.Sessions}.Tests`, `app/Nx.UI.Tests`, `wasm/Nx.Web.Tests`
- `deploy/`: `docker-compose.yml` (production/staging stack), `docker-compose.dev.yml` (development dependencies only), `docker/*.Dockerfile`, `remote-deploy.sh`, `.env.example`, `seaweedfs/`
- `scripts/`: repository administration scripts (GitHub Environments bootstrap)
- `docs/`: `deploy/`, `execution/`, `assets/`

No compose or other deployment file lives at the repository root; build/tooling files (`Nx.sln`, `Directory.*.props`, `nuget.config`, `.editorconfig`, `.dockerignore`) must stay at the root.

Never reference or depend on external legacy systems, their paths, ADRs, or opcode numbers.

## Skills Index (`.agents/skills/`)

| Skill | Load when |
|:--|:--|
| `nalix-core` | Server hosting, transports, handshake/pinning, `WireHello`, packets/opcodes, middleware order, client SDK |
| `chat-domain` | Organizations, rooms, threads, `room_seq` ordering, `client_msg_id` dedupe, ack/sync, reactions, search, retention, oversee |
| `omnichannel` | `Zalo.Net`, Facebook Messenger webhooks, contact merge, routing/assignment, tags, notes, quick replies |
| `avalonia-client` | Avalonia 12 solution/MVVM/AOT, mobile/desktop constraints, message list, Vietnamese IME, choose-server, offline sync |
| `identity-and-deployment` | Standalone PBKDF2 auth, server bootstrap/provisioning, sessions, 2-tier RBAC, TOFU key pinning, organization isolation, SaaS/self-host, VN PDP Law 91/2025 |
| `admin-portal` | Blazor WebAssembly admin portal under `wasm/`: pinned-key config, persistent session vault, CSP, service worker, silent update, splash, browser smoke |
| `csharp-aot` | C# 14/.NET 10 conventions, central package management, Native AOT, Npgsql data access, logging, allocations |
| `testing` | xUnit, Testcontainers (PostgreSQL/SeaweedFS), Nalix in-process tests, Avalonia headless UI, isolation & wire tests |
| `review-gates` | Pre-commit / pre-merge checklist (AOT publish, isolation, privacy, protocol version bump, ADRs) |
| `do-not-do` | Fast prohibition check before writing, reviewing, or committing any Nx code |
| `prompt-author` | Authoring a numbered execution prompt under `docs/execution/<N>-<slug>.md` without executing it |
| `prompt-execute` | Unattended execution of one or more numbered prompts from `docs/execution/` into draft PRs |
| `prompt-orchestrate` | Coordinator mode: authoring prompts, dispatching executor/reviewer sessions, and triaging `blocked` issues |
