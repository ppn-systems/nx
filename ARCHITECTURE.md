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
    PORTAL["Admin portal<br/>(Blazor WebAssembly static site)"] -->|"WSS (pinned server key)"| HOST
```

## Core Principles

1. **Nalix for realtime, slim HTTP sidecar only for HTTP boundaries:**
   - All application commands travel over Nalix binary packets (`contracts/` → `server/Nx.Handlers`).
   - `satellites/Nx.Sidecar` handles **only** inbound Facebook webhooks, S3 presigned URL handoff, and `GET /healthz`; server discovery uses the Nalix WebSocket TOFU probe.
2. **Isolated channel connectors (`satellites/`):**
   - `Nx.Connector.Zalo` and `Nx.Connector.Messenger` run as separate processes communicating with `Nx.Host` durably through PostgreSQL inbox/outbox tables and `LISTEN`/`NOTIFY`.
3. **Native AOT & zero reflection:**
   - Server and satellites target `PublishAot=true` with warnings as errors, using source generators (`Nalix.Codec`, `System.Text.Json` contexts, `[LoggerMessage]` in each project's `Internal/Logging.cs`, plus `LoggerMessage.Define` delegates in a few feature `*Logging.cs` files) instead of reflection.
4. **Organization isolation & server key pinning:**
   - Every table and query is scoped by `organization_id` (fail-closed).
   - Sign-in is Email + Password for members pre-provisioned by organization admins (PBKDF2-HMAC-SHA512); there is no external tenant registry and no OIDC.
   - Clients probe the Nalix WebSocket (TOFU), show the server key fingerprint, and pin the X25519 key (`AllowTofu = false` afterwards).
5. **Privacy & security:**
   - Encrypted in transit and at rest; no E2EE (required for server-side search, audit, and omnichannel).
   - Push notification payloads (FCM/APNs/desktop) never contain message text.
