# Deployment Topologies, Operations

## 1. Components

| Component | Role | Exposure |
|---|---|---|
| `Nx.Host` | Nalix host (Native AOT): all app commands, realtime, auth | Nalix WebSocket `/ws/` (the only transport) behind the reverse proxy / Cloudflare Tunnel |
| `Nx.Sidecar` | Minimal HTTP: Facebook webhooks, file presign/upload/download, `/healthz` | HTTPS via reverse proxy |
| `Nx.Connector.Zalo` / `Nx.Connector.Messenger` | Isolated omnichannel satellites (`Zalo.Net`, Meta Graph API outbound) | PG inbox/outbox + `LISTEN/NOTIFY` (+ sweep); no public port |
| PostgreSQL | System of record (one database per deployment; organization isolation by `organization_id` + RLS) | Private network only |
| Object storage | R2 (SaaS) / SeaweedFS (S3-compatible) or local disk (self-host); private buckets, presigned URLs | Presigned URLs only |
| Reverse proxy | TLS termination for sidecar + WSS (Caddy/Traefik/nginx — TBD default) | 443 |

Sidecar and server share the DB; sidecar never implements chat logic. Sidecar → server signalling
(e.g. "file uploaded", "webhook received") goes through PostgreSQL (`LISTEN/NOTIFY` or outbox table)
— TBD; no extra HTTP between them.

## 2. Transport security & TLS

- WebSocket (`/ws/`, the only transport): TLS (`wss://`) terminates at the reverse proxy / Cloudflare Tunnel; Nalix encryption (X25519 + ChaCha20-Poly1305) stays on inside (defense in depth). The client pins the server key after the user confirms the TOFU fingerprint (`AllowTofu=false`). TBD: whether to disable inner encryption on WSS for CPU savings, default keep it.
- Reverse proxy must pass the real client IP: `Nx.Host` honours the forwarded header only from the peers listed in `NX_TRUSTED_PROXIES` (compose pins `cloudflared` at `172.30.77.2/32`), never from an unlisted peer and never `/0`.
- Certificates: ACME (Let's Encrypt) for internet-facing self-host; customer-provided cert for
  intranet. HSTS on sidecar. TLS 1.2+ only, prefer 1.3.
- At rest: PostgreSQL volume encryption (disk/LUKS/cloud) + encrypted backups; object storage SSE.
  TBD: application-level column encryption for omnichannel contact PII.

## 3. SaaS topology

- N shared nodes, each = one `Nx.Host` (+ `Nx.Sidecar` and `Nx.Connector.*`) process group, many organizations per node, one organization per
  node exactly. Shared or per-node PostgreSQL: TBD (default: one PostgreSQL cluster per node group;
  organization data never split across clusters).
- Control plane keeps `organization_routes(organization_id, node_id, state[active|moving|readonly], epoch)` and
  `nodes(node_id, realtime_endpoints, x25519_pub)`. TBD: control plane lives in a small Nx control service (no backplane).
- Client reach (default, "redirect-after-auth"):
  1. Client connects to the SaaS entry host (any node).
  2. Signs in (Email + Password). Node resolves `organization_id → node_id`.
  3. If not local: reply `Redirect{endpoint, node_x25519_pub, handoff_ticket}`; ticket is opaque,
     single-use, 60 s, bound to `(organization_id, account_id, device_id)` and validated by the target node
     against the shared DB/control plane. The client pins the target node key through the TOFU confirmation (`HostKeyMismatch` = refuse).
  4. Client caches `home_node` per server profile and connects there directly next time; on
     `WrongNode{epoch}` it falls back to step 1.
- Organization move: set `readonly` → drain/disconnect with `Moving` notice → copy/attach data → flip route
  `epoch++` → clients get `WrongNode` and reconnect. Rare, operator-initiated.
- Backplane seam: route all cross-connection fan-out through an `IFanout` interface whose v1
  implementation is in-process (`ConnectionHub.BroadcastAsync/MulticastAsync`). Do not build
  Redis/Valkey until a single organization outgrows a node.

## 4. Self-host topology (single node, docker compose)

Dev dependencies are `deploy/docker-compose.dev.yml` and are never used for self-host.

Services (`deploy/docker-compose.yml`): `postgres`, one-shot `postgres-roles-init` and `migrate-init`, `host`, `sidecar`, `connector-zalo` and `connector-messenger` (profile `omnichannel`), `fcm`, `cloudflared`, and optionally `object-storage` + `object-storage-init` (SeaweedFS, profile `self-host-storage`; or `NX_STORAGE=local`).
Rules:
- Images: Native AOT on minimal base (chiseled/distroless), non-root, read-only root FS,
  `HEALTHCHECK`. Pin versions by digest in the shipped compose file.
- Volumes: `nx_postgres_data`, `nx_seaweedfs_data`, `nx_host_identity` (server X25519 key, mounted at `/var/lib/nx/identity`,
  `NX_CERT_PATH=/var/lib/nx/identity/host.cert`).
- Secrets via files (`/run/secrets/*`): DB password, S3 keys, Facebook app
  secret, Zalo session material, backup encryption key. Never env vars in plain compose for secrets
  meant to survive `docker inspect` review (TBD: accept env for small installs).
- No service publishes a host port (see the header comment of `deploy/docker-compose.yml`); ingress is the Cloudflare Tunnel (`cloudflared`, `docs/deploy/cloudflare-tunnel.md`); postgres/object-storage stay on the internal network.
  SeaweedFS presigned URLs must use the public hostname (`files-<env>` route, Host header not overridden), not the internal one.
- First-run wizard (admin client, over Nalix packets): create first organization owner binding.
- Sizing guide TBD (benchmark per 1k concurrent users).

## 5. Upgrades & protocol compatibility

- `WireProtocol.Version` (`public const ushort Version = 1;` in `Nx.Contracts.Common`) is compared strictly for **exact equality (`==`)** in `C2S/WireHello` (`ProtocolVersion`, `ClientPlatform`, `Build`) → `S2C/WireHelloReply` (`WireHelloStatus`, `RequiredVersion`), never `>=` or `min..max` ranges. `WireHello` is frozen forever.
- On `VersionMismatch`, the server sends `WireHelloReply` with `RequiredVersion` and disconnects; repeat `WireHello` returns `WireHelloStatus.AlreadyNegotiated`. Auth runs only after `WireHello` succeeds (no `SessionToken` in `WireHello`).
- Nalix wire format is positional → never reorder or retype fields; additive changes use new packets/opcodes in their module `*OpCode` band.
- DB migrations: forward-only, numbered SQL (first file `0001_baseline.sql`; next `0003_<slug>.sql`), expand → deploy → contract across two releases; run at
  server startup under `pg_advisory_lock`; sidecar waits for schema version. No downgrades after a
  migration — restore from backup instead.
- Self-host upgrade procedure: backup → pull pinned images → `docker compose up -d` → health check.
- SaaS: rolling per node; organizations on a node experience one reconnect; clients auto-reconnect with
  Nalix session resume, then re-authenticate check (see sessions reference).

## 6. Backups & recovery

- PostgreSQL: continuous WAL archiving + nightly base backup (pgBackRest or WAL-G — TBD) to an
  object-store bucket separate from user files; PITR. Encrypt with a key not stored on the same host.
- v1 baseline: daily encrypted logical dump + pre-deploy dump to a dedicated off-site bucket (docs/deploy/restore.md); PITR remains TBD.
- Object storage: bucket versioning + lifecycle; for self-host SeaweedFS, sync to an off-site S3 target with any S3 sync tool.
- Include `nx_host_identity` (sealed) and config in backups; losing the identity key means
  every client sees a key-change warning.
- Retention of backups must honour erasure: document that erased data persists in backups until
  backup expiry (TBD max: 35 d) and is not restored into production after erasure (replay erasure log
  after restore).
- Restore drill: quarterly for SaaS, documented runbook for self-host. RPO/RTO targets TBD
  (proposal SaaS RPO 5 min, RTO 4 h).
- Per-organization export/restore (SaaS organization move or customer exit): organization-scoped logical dump by `organization_id`.
