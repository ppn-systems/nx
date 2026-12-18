# Deployment Topologies, Activation, Discovery, Operations

## 1. Components

| Component | Role | Exposure |
|---|---|---|
| `Nx.Host` | Nalix host (Native AOT): all app commands, realtime, auth | Nalix TCP port (+ WebSocket fallback for restrictive networks) |
| `Nx.Sidecar` | Minimal HTTP: Facebook webhooks, file presign/upload/download, `/.well-known/nx-chat` | HTTPS via reverse proxy |
| `Nx.Connector.Zalo` / `Nx.Connector.Messenger` | Isolated omnichannel satellites (`Zalo.Net`, Meta Graph API outbound) | PG inbox/outbox + `LISTEN/NOTIFY` (+ sweep); no public port |
| PostgreSQL | System of record (one database per deployment; org isolation by `org_id` + RLS) | Private network only |
| Object storage | R2 (SaaS) / SeaweedFS (S3-compatible) or local disk (self-host); private buckets, presigned URLs | Presigned URLs only |
| Reverse proxy | TLS termination for sidecar + WSS (Caddy/Traefik/nginx — TBD default) | 443 |

Sidecar and server share the DB; sidecar never implements chat logic. Sidecar → server signalling
(e.g. "file uploaded", "webhook received") goes through PostgreSQL (`LISTEN/NOTIFY` or outbox table)
— TBD; no extra HTTP between them.

## 2. Transport security & TLS

- Nalix TCP: Nalix X25519 handshake + ChaCha20-Poly1305 is the encryption; no TLS needed on that
  port. Client pins the server key from the Tenant Registry-signed discovery doc (`AllowTofu=false`) and sets
  `EncryptRequestsByDefault=true` (Nalix `TransportOptions`, verified) when TLS is absent.
- WebSocket (fallback for restrictive networks): TLS (`wss://`) at the reverse proxy; Nalix encryption still on inside (defense in depth).
  TBD: whether to disable inner encryption on WSS for CPU savings — default keep it.
- Reverse proxy must pass the real client IP; configure Nalix `ConnectionGuard` trusted proxies so
  `X-Forwarded-For` is trusted only from the proxy (Nalix rule).
- Certificates: ACME (Let's Encrypt) for internet-facing self-host; customer-provided cert for
  intranet. HSTS on sidecar. TLS 1.2+ only, prefer 1.3.
- At rest: PostgreSQL volume encryption (disk/LUKS/cloud) + encrypted backups; object storage SSE.
  TBD: application-level column encryption for omnichannel contact PII.

## 3. SaaS topology

- N shared nodes, each = one `Nx.Host` (+ `Nx.Sidecar` and `Nx.Connector.*`) process group, many orgs per node, one org per
  node exactly. Shared or per-node PostgreSQL: TBD (default: one PostgreSQL cluster per node group;
  org data never split across clusters).
- Control plane keeps `org_routes(org_id, node_id, state[active|moving|readonly], epoch)` and
  `nodes(node_id, realtime_endpoints, x25519_pub, activation)`. TBD: control plane lives in Tenant Registry or
  in a small Nx control service (no backplane either way).
- Client reach (default, "redirect-after-auth"):
  1. Client connects to the SaaS entry host from the discovery doc (any node).
  2. Signs in (OIDC + Tenant Registry). Node resolves `org_id → node_id`.
  3. If not local: reply `Redirect{endpoint, node_x25519_pub, handoff_ticket}`; ticket is opaque,
     single-use, 60 s, bound to `(org_id, account_id, device_id)` and validated by the target node
     against the shared DB/control plane. The target node key must appear in the SaaS discovery doc
     node list (signed) — client refuses unlisted keys.
  4. Client caches `home_node` per server profile and connects there directly next time; on
     `WrongNode{epoch}` it falls back to step 1.
- Org move: set `readonly` → drain/disconnect with `Moving` notice → copy/attach data → flip route
  `epoch++` → clients get `WrongNode` and reconnect. Rare, operator-initiated.
- Backplane seam: route all cross-connection fan-out through an `IFanout` interface whose v1
  implementation is in-process (`ConnectionHub.BroadcastAsync/MulticastAsync`). Do not build
  Redis/Valkey until a single org outgrows a node.

## 4. Self-host topology (single node, docker compose)

Dev dependencies are `deploy/docker-compose.dev.yml` and are never used for self-host.

Services: `proxy`, `nx-host`, `nx-sidecar`, `nx-connector-zalo`, `nx-connector-messenger`, `postgres`, `object-storage` (SeaweedFS, profile `self-host-storage`, optional; or `NX_STORAGE=local`).
Rules:
- Images: Native AOT on minimal base (chiseled/distroless), non-root, read-only root FS,
  `HEALTHCHECK`. Pin versions by digest in the shipped compose file.
- Volumes: `nx_postgres_data`, `nx_seaweedfs_data`, `nx-identity` (server X25519 key + activation proof; verify the
  default certificate path used by Nalix `FileCertificateStore` and mount it here), `nx-config`.
- Secrets via files (`/run/secrets/*`): DB password, S3 keys, IdP client secrets, Facebook app
  secret, Zalo session material, backup encryption key. Never env vars in plain compose for secrets
  meant to survive `docker inspect` review (TBD: accept env for small installs).
- Only `proxy` (443) and the Nalix TCP port are published; postgres/object-storage stay on the internal network.
  SeaweedFS presigned URLs must use the public hostname (`files-<env>` route, Host header not overridden), not the internal one.
- First-run wizard (admin client, over Nalix packets): enter Tenant Registry activation code → activation →
  configure IdPs (Google client IDs/secret, Entra app id + allowed tenants) → create first org owner
  binding.
- Sizing guide TBD (benchmark per 1k concurrent users).

## 5. Discovery document (served by `Nx.Sidecar`)

`GET https://{host}/.well-known/nx-chat`, `Cache-Control: max-age=300`,
`application/json`. Unauthenticated, contains no tenant data.

```jsonc
{
  "v": 1,
  "server_name": "Truong THPT ABC",
  "logo_url": "https://{host}/.well-known/nx-logo.png",
  "deployment": "self_host",               // or "saas"
  "server_version": "1.4.2",
  "wire_protocol_version": 1,
  "auth_methods": [
    { "provider": "google", "client_ids": { "android": "...", "ios": "...", "desktop": "..." }, "hosted_domains": ["abc.edu.vn"] },
    { "provider": "entra",  "client_id": "...", "authority": "https://login.microsoftonline.com/organizations/v2.0" }
  ],
  "realtime": [
    { "transport": "tcp", "host": "chat.abc.edu.vn", "port": 57000 },
    { "transport": "wss", "url": "wss://chat.abc.edu.vn/nx" }
  ],
  "server_public_key": "<X25519 hex>",
  "nodes": [ { "node_id": "n1", "x25519_pub": "...", "realtime": [ ... ] } ],   // SaaS only
  "files_base_url": "https://chat.abc.edu.vn/files",
  "activation": { "proof": "<base64 canonical payload>", "sig": "<base64>", "key_id": "nx-2026-1", "not_after": "2027-01-15T00:00:00Z" },
  "privacy_notice_url": "https://...",
  "min_client_version": { "windows": "1.3.0", "android": "1.3.0" }
}
```

Client verification on the choose-server screen (all must pass, else refuse):
1. Fetch over HTTPS with normal certificate validation (no user overrides).
2. Verify `activation.sig` over `activation.proof` with a compiled-in Tenant Registry root key (`key_id` known).
3. Proof's `hostname` == the host the user entered; proof's `x25519_pub` == `server_public_key`
   (and SaaS: every `nodes[].x25519_pub` is covered by the proof or a per-node proof);
   `endpoints_hash` matches `realtime`; `now < not_after` (TBD tolerance for client clock skew).
4. `wire_protocol_version == WireProtocol.Version` (exact equality); else "update app" / "server too old".
5. TBD: online check with Tenant Registry (revocation) — default: required on first add, best-effort afterwards.
6. Store a server profile `{host, server_public_key, home_node?}`; key change later = re-run full
   verification and show a security warning if the proof is invalid.
Fields not covered by the signature (`server_name`, `logo_url`, auth client IDs) are display/config
only; TBD: include `server_name` in the proof to prevent phishing renames.

## 6. Upgrades & protocol compatibility

- `WireProtocol.Version` (`public const ushort Version = 1;` in `Nx.Contracts.Common`) is compared strictly for **exact equality (`==`)** in `C2S/WireHello` (`ProtocolVersion`, `ClientPlatform`, `Build`) → `S2C/WireHelloReply` (`WireHelloStatus`, `RequiredVersion`), never `>=` or `min..max` ranges. `WireHello` is frozen forever.
- On `VersionMismatch`, the server sends `WireHelloReply` with `RequiredVersion` and disconnects; repeat `WireHello` returns `WireHelloStatus.AlreadyNegotiated`. Auth runs only after `WireHello` succeeds (no `SessionToken` in `WireHello`).
- Nalix wire format is positional → never reorder or retype fields; additive changes use new packets/opcodes in their module `*OpCode` band.
- DB migrations: forward-only, numbered SQL, expand → deploy → contract across two releases; run at
  server startup under `pg_advisory_lock`; sidecar waits for schema version. No downgrades after a
  migration — restore from backup instead.
- Self-host upgrade procedure: backup → pull pinned images → `docker compose up -d` → health check
  → verify activation still valid (version may be part of the proof → renewal on upgrade, TBD).
- SaaS: rolling per node; orgs on a node experience one reconnect; clients auto-reconnect with
  Nalix session resume, then re-authenticate check (see sessions reference).

## 7. Backups & recovery

- PostgreSQL: continuous WAL archiving + nightly base backup (pgBackRest or WAL-G — TBD) to an
  object-store bucket separate from user files; PITR. Encrypt with a key not stored on the same host.
- Object storage: bucket versioning + lifecycle; for self-host SeaweedFS, sync to an off-site S3 target with any S3 sync tool.
- Include `nx-identity` (sealed) and config in backups; losing the identity key = re-activation and
  every client sees a key-change warning.
- Retention of backups must honour erasure: document that erased data persists in backups until
  backup expiry (TBD max: 35 d) and is not restored into production after erasure (replay erasure log
  after restore).
- Restore drill: quarterly for SaaS, documented runbook for self-host. RPO/RTO targets TBD
  (proposal SaaS RPO 5 min, RTO 4 h).
- Per-org export/restore (SaaS org move or customer exit): org-scoped logical dump by `org_id`.
