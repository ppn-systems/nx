# Nx — Agent Instructions

Nx is an internal-team chat and omnichannel inbox platform built on **Nalix** and **Avalonia UI**.

## Locked Architecture Decisions

- **Realtime core:** **Nalix over WebSocket (`/ws/`)** is the sole realtime/command transport (`MapWebSocket<DefaultProtocol>()` on `server/Nx.Host`, `WebSocketSession` in `app/Nx.Socket`) with X25519 key pinning (`AllowTofu = false`). Keep Nalix server types in `server/Nx.Handlers` and `server/Nx.Host`, and Nalix client types in `app/Nx.Socket`. Domain/application/UI layers never reference `Nalix.*`.
- **Satellites (`satellites/`):**
  - `satellites/Nx.Sidecar` is the only HTTP/ASP.NET Core (`PublishAot=true`) surface, allowed **only** for:
    1. Inbound Facebook Messenger webhooks (`X-Hub-Signature-256` verified)
    2. File upload/download presign / S3 handoff
    3. Server discovery document (`/.well-known/nx-chat`) for the "choose server" screen
    No other HTTP/REST endpoints; all application commands travel over Nalix packets.
  - `satellites/Nx.Connector.Zalo` (`Zalo.Net`) and `satellites/Nx.Connector.Messenger` (Meta Graph API outbound) run as isolated satellite processes communicating with `Nx.Host` via PostgreSQL inbox/outbox tables + `LISTEN/NOTIFY` (+ periodic fallback sweep).
- **Wire protocol:** `WireProtocol.Version` (`ushort`) in `Nx.Contracts.Common`, compared for **exact equality (`==`)** via `C2S/WireHello` (`0x7F01`) and `S2C/WireHelloReply` (`0x7F02`) before any other app opcode.
- **Runtime & AOT:** .NET 10, **Native AOT** and trimming-safe on server and satellites (`PublishAot=true`, warnings as errors). Source generators only — no reflection serializers, no EF Core.
- **Data & storage:** **PostgreSQL** via **Npgsql + hand-written SQL / Dapper.AOT**. Object storage via **S3-compatible** private buckets (Cloudflare R2 for SaaS, MinIO/disk for self-host) with short-lived presigned URLs.
- **Topology & scaling:** SaaS (shared cluster, sharded so **one organization lives entirely on one node**) + self-host (single-node Docker Compose). No Redis/Valkey backplane in v1; keep a clean seam for one if a single org outgrows a node.
- **Tenancy & identity:** Strict **per-organization isolation** (`organization_id` in every table and every query, fail-closed). No cross-org messaging, no friending; directory = members of the org. Org admins create/invite accounts (no self sign-up). Sign-in via Google / Microsoft Entra OIDC, followed by an **Tenant Registry registry check** (`ITenantRegistry` abstract contract — service not built yet). Self-hosted servers must be activated with Tenant Registry; clients pin server public keys and reject unactivated servers.
- **Clients:** **Avalonia 12** for Windows, macOS, Android, and iOS (no Browser WASM head), sharing `ui/Nx.UI.{Core,ViewModels,Components}`, `app/Nx.Shell`, and `app/Nx.Socket` with platform heads `app/Nx.{Desktop,Android,iOS}`. Vietnamese IME (Telex/VNI) and unaccented Vietnamese search are first-class requirements.
- **v1 Scope:**
  - **Internal chat:** 1-1 DM, public (org-wide) & private channels, inline quote-replies (`ReplyToMessageId`, Zalo/Telegram style), emoji reactions, edit/recall, read receipts & typing, `@user`/`@all` mentions, files/images/video, search, pins, drafts, auto-groups (class/campus/team), read-only audited "oversee" mode. Uses `Guid` (`Guid.CreateVersion7()`) primary keys, monotonic per-room `long RoomSeq`, and individual per-verb write packets.
  - **Omnichannel:** Zalo personal (`Zalo.Net`) + Facebook Page Messenger (messages only; no FB comments, Instagram, or Zalo OA in v1); assign, auto-distribution (round-robin / load-based), tags, internal notes, quick replies, unified contact merge.
  - **Security & privacy:** Encrypt in transit (Nalix X25519 + ChaCha20-Poly1305 / TLS) and at rest; **no E2EE**; push payloads (FCM/APNs/desktop) never contain message text; comply with Vietnam PDP Law 91/2025 + Decree 356/2025.

## Repository Layout

There is `Nx.sln` at root containing production projects only (no `tests/`), plus per-folder `.slnx` solutions (`contracts/Nx.Contracts.slnx`, `server/Nx.Host.slnx`, `satellites/Nx.Satellites.slnx`, `ui/Nx.UI.slnx`, `app/Nx.Desktop.slnx`, `app/Nx.Mobile.slnx`, and `tests/Nx.Tests.slnx`) for scoped builds and IDE loading.

- `contracts/`: `Nx.Contracts.{Common,Identity,Chat,Omnichannel,Storage}`
- `server/`: `Nx.{Domain,Abstractions,Application,Infrastructure,Handlers,Host}`
- `satellites/`: `Nx.{Sidecar,Connector.Zalo,Connector.Messenger}`
- `ui/`: `Nx.UI.{Core,ViewModels,Components}`
- `app/`: `Nx.{Socket,Shell,Desktop,Android,iOS}`
- `tests/`: `architecture/Nx.Architecture.Tests`, `contracts/Nx.Contracts.Tests`, `server/Nx.{Application,Host}.Tests`, `app/Nx.{Socket,UI}.Tests`

Never reference or depend on external legacy systems, their paths, ADRs, or opcode numbers.

## Skills Index (`.agents/skills/`)

| Skill | Load when |
|:--|:--|
| `nalix-core` | Server hosting, transports, handshake/pinning, `WireHello`, packets/opcodes, middleware order, client SDK |
| `chat-domain` | Orgs, rooms, threads, `room_seq` ordering, `client_msg_id` dedupe, ack/sync, reactions, search, retention, oversee |
| `omnichannel` | `Zalo.Net`, Facebook Messenger webhooks, contact merge, routing/assignment, tags, notes, quick replies |
| `avalonia-client` | Avalonia 12 solution/MVVM/AOT, mobile/desktop constraints, message list, Vietnamese IME, choose-server, offline sync |
| `identity-and-deployment` | Google/Entra OIDC, `ITenantRegistry`, sessions, RBAC, org isolation, SaaS/self-host, activation, VN PDP Law 91/2025 |
| `csharp-aot` | C# 14/.NET 10 conventions, central package management, Native AOT, Dapper.AOT, logging, allocations |
| `testing` | xUnit, Testcontainers (PostgreSQL/MinIO), Nalix in-process tests, Avalonia headless UI, isolation & wire tests |
| `review-gates` | Pre-commit / pre-merge checklist (AOT publish, isolation, privacy, protocol version bump, ADRs) |
| `do-not-do` | Fast prohibition check before writing, reviewing, or committing any Nx code |
