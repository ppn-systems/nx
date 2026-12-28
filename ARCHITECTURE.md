# Architecture

## System Topology

```mermaid
flowchart LR
    APP["Avalonia Client<br/>(Desktop / Android / iOS)"] -->|"HTTPS: presign"| SIDECAR["Nx.Sidecar<br/>(ASP.NET Core Slim AOT)"]
    APP -->|"WSS /ws/ (Nalix X25519 + ChaCha20)"| HOST["Nx.Host<br/>(Nalix Realtime Server)"]
    HOST --> DB[("PostgreSQL<br/>(Npgsql, hand-written SQL)")]
    SIDECAR --> DB
    SIDECAR --> S3[("S3 / R2 / SeaweedFS<br/>(Private + Presigned)")]
    FB["Facebook Messenger"] -->|"Webhook (X-Hub-Signature-256)"| SIDECAR
    ZALO["Zalo"] <-->|"Zalo.Net"| ZCONN["Nx.Connector.Zalo"]
    FBGRAPH["Meta Graph API"] <-- "Outbound" --> MCONN["Nx.Connector.Messenger"]
    ZCONN <-->|"Inbox/Outbox + LISTEN/NOTIFY"| DB
    MCONN <-- "Outbox + LISTEN/NOTIFY" --> DB
    FCM["Nx.FCM<br/>(push delivery satellite)"] <-->|"notification_outbox + LISTEN/NOTIFY"| DB
    FCM -->|"HTTPS (FCM / APNs / WNS)"| PUSH["Push providers"]
    BACKUP["db-backup<br/>(age-encrypted pg_dump)"] --> DB
    BACKUP --> BS3[("Backup S3 Bucket<br/>(Separate, Off-site)")]
    PORTAL["Admin portal<br/>(Blazor WebAssembly static site)"] -->|"WSS (pinned key or TOFU)"| HOST
```

## Core Principles

1. **Nalix for realtime, slim HTTP sidecar only for HTTP boundaries:**
   - All application commands travel over Nalix binary packets (`contracts/` → `server/Nx.Handlers`).
   - `satellites/Nx.Sidecar` handles **only** inbound Facebook webhooks, S3 presigned URL handoff, and `GET /healthz`; server discovery uses the Nalix WebSocket TOFU probe (`ServerProbeClient`).
2. **Isolated channel connectors & push satellite (`satellites/`):**
   - `Nx.Connector.Zalo` (personal Zalo: messaging plus agent-initiated group chat, friend requests, find-by-phone, and opt-in conversation marker sync) and `Nx.Connector.Messenger` (Meta Graph API outbound + inbound media staging) run as separate processes built on `Nx.Satellites.Runtime` (`IChannelConnector` + optional capability interfaces), communicating with `Nx.Host` durably through PostgreSQL inbox/outbox tables and `LISTEN`/`NOTIFY`.
   - `ChannelCapabilitiesTable` in `Nx.Contracts.Omnichannel` is the single compiled place that names platforms; domain, handlers, host, and clients do not branch on `ChannelKind` outside it.
   - `Nx.FCM` delivers push notifications via FCM (Android), direct APNs (iOS / macOS), and WNS (Windows) over outbound HTTPS only.
   - Shared satellite libraries live in `Nx.Satellites.Http`, `Nx.Satellites.Media`, and `Nx.Satellites.Runtime`.
3. **Native AOT & zero reflection:**
   - Server and satellites target `PublishAot=true` with warnings as errors, using source generators (`Nalix.Codec`, `System.Text.Json` contexts, `[LoggerMessage]` in each project's `Internal/Logging.cs`, plus `LoggerMessage.Define` delegates in a few feature `*Logging.cs` files) instead of reflection.
   - Server projects (`server/`) forbid `System.Security.Cryptography` and use Nalix cryptography instead.
4. **Organization isolation & server key pinning:**
   - Every table and query is scoped by `organization_id` (fail-closed, enforced with PostgreSQL RLS under the `nx_runtime` role).
   - Sign-in is Email + Password for members pre-provisioned by organization admins (PBKDF2-HMAC-SHA512); there is no external tenant registry and no OIDC.
   - Native clients probe the Nalix WebSocket (TOFU), show the server X25519 key fingerprint, and pin the key (`AllowTofu = false` afterwards). The admin portal uses `Server:PublicKeyHex` when configured, or falls back to the same TOFU confirmation flow stored per server in the browser.
5. **Privacy, storage & security:**
   - Encrypted in transit (Nalix X25519 + ChaCha20-Poly1305 / TLS) and at rest; no E2EE (required for server-side search, audit, and omnichannel).
   - Media uses private S3-compatible buckets (Cloudflare R2 for SaaS, optional SeaweedFS `self-host-storage` profile for self-host) with short-lived presigned URLs.
   - `db-backup` runs `age`-encrypted `pg_dump` backups to a separate off-site S3 bucket daily and before each deploy.
   - Push notification payloads (FCM/APNs/WNS) and logs never contain message text. A notification the desktop app makes itself names the sender and, unless turned off or locked, shows the text.
