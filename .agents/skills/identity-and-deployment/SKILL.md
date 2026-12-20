---
name: identity-and-deployment
description: >-
  Use when designing or changing Nx sign-in (pre-provisioned Email + Password, PBKDF2),
  Nx session tokens and device sessions, organization-admin provisioning, organization/room roles and
  permissions, per-organization isolation (organization_id in every table and query), SaaS
  organization->node routing, self-host docker compose, server identity keypair and the "choose
  server" TOFU trust chain, TLS, backups, upgrades/protocol compatibility, or Vietnam
  PDP Law 91/2025 + Decree 356/2025 obligations (consent, retention, breach notification,
  cross-border transfer).
---

# Identity, Tenancy, Standalone Auth & RBAC

Nx is completely standalone (no central registry or activation proof). A user exists only because an organization admin pre-provisioned them (with a password account) inside an existing organization in PostgreSQL.

## Trust chain (memorize)

```
Client connects directly to WebSocket (`wss://host/ws/` or loopback `ws://`)
  └→ Unknown host: temporary `AllowTofu = true, PersistTofuKey = false` probe → `WireHello` → disconnect
       └→ SSH-style confirmation modal (`SHA256:<base64>` fingerprint) → user clicks Trust & Pin → `IKnownHostStore`
  └→ Known host: `AllowTofu = false`, `ServerPublicKey = pinnedKeyHex` (hard-fail on `HostKeyMismatch`)
       └→ Nalix handshake (X25519 EE+SE) → C2S/WireHello → S2C/WireHelloReply
            (the browser admin portal follows the same chain; an optional configured `Server:PublicKeyHex` takes precedence over the probe)
            └→ Pre-provisioned Email+Password (PBKDF2-HMAC-SHA512)
                 └→ Nx issues opaque per-device session token + compiles 2-tier RBAC `EffectivePermissionSet`
```

## Non-negotiables — Sign-in

- **Email + Password** (`Nalix.Codec.Security.Hashing.Pbkdf2.Encoded`, HMAC-Keccak256) is the only sign-in method.
- **Pre-provisioned invariant:** Organizations are created via `ServerBootstrapService` / System Admin; members MUST already exist (active password account or pending invite) inside that organization. Never auto-create members by email domain.
- Constant-time dummy password verification runs on unknown organization/email to prevent account enumeration.

## Non-negotiables — Sessions

- Nx session token = opaque 256-bit CSPRNG value, one per device; server stores only its SHA-256 hash with `(organization_id, account_id, device_id)`. No JWT session tokens (cannot be revoked without a server lookup anyway).
- Rotate on every authenticate; previous token honored ≤ 60 s for lost replies; reuse after that = theft → revoke that device session.
- Idle expiry 30 d, absolute 90 d (TBD: per-organization policy override). Revocation must disconnect live connections immediately (stream **and** any datagram connections of the same stream).
- Nalix session *resume* (transport reconnect) is not authentication: on resume re-check the device session's revocation epoch before restoring `connection.Level`.
- Client stores the token in OS secure storage (DPAPI / Keychain / Android Keystore).

## Non-negotiables — Tenancy & authorization

- Every table carries `organization_id`; PKs and FKs are composite `(organization_id, id)`; every SQL statement filters `organization_id = @organization_id`. `organization_id` comes from the authenticated connection context, never from a packet field.
- Defense in depth: PostgreSQL RLS with `FORCE ROW LEVEL SECURITY`, app role is not table owner, `set_config('nx.organization_id', ..., true)` per transaction (`TenancySql`). Missing organization context = zero rows / exception, never "all organizations".
- In-memory caches, rate-limit buckets, search indexes, object-storage keys (`{organizationId:N}/<folder>/{objectId:N}`, `StorageDomainPolicy.BuildObjectKey`) and broadcast fan-out are all organization-scoped.
- Coarse gate: Nalix `[PacketPermission(PermissionLevel.X)]` (verified enum: `NONE, POW_VERIFIED, ESTABLISHED, OBSERVER, GUEST, READ_ONLY, USER, SUPERVISOR, TENANT_ADMINISTRATOR, SYSTEM_ADMINISTRATOR, OWNER`). Fine-grained organization/room permission checks happen in the handler/service, always server-side.
- Accounts are created only by organization admins (single, bulk import, TBD directory sync). Invites are single-use, hashed, 7-day expiry, bound to the invited email.

## Non-negotiables — Deployment

- One organization lives entirely on one node. SaaS keeps an organization→node map; clients learn their home node after sign-in (redirect with handoff ticket) and cache it. Keep a backplane seam (interface), do not build it.
- Self-host = one docker compose: `Nx.Host` (`server/Nx.Host`, Native AOT), `Nx.Sidecar` (`satellites/Nx.Sidecar`), `Nx.Connector.Zalo`, `Nx.Connector.Messenger`, `Nx.FCM` (optional, profile `push`), PostgreSQL, SeaweedFS (or local disk), plus a `cloudflared` tunnel for ingress (`deploy/docker-compose.yml`).
- HTTP sidecar (`Nx.Sidecar`) serves only: Facebook webhooks, file presign/upload/download, `/healthz`. Any other HTTP endpoint is a violation.
- Server X25519 identity key is a crown jewel: persisted volume (`nx_host_identity`, `docs/deploy/README.md:46-49`), included (encrypted) in backups.
- `C2S/WireHello` → `S2C/WireHelloReply` rejects mismatches (`WireHelloStatus.VersionMismatch` + `RequiredVersion` + disconnect) and clients show "update required". Wire changes are additive (new opcodes), never field reorders.
- Backups: PostgreSQL PITR (base backup + WAL archive) + object-store versioning, encrypted, restore-tested. Migrations are forward-only expand/contract, run under an advisory lock.

## Decisions (one-line rationale)

| Decision | Rationale |
|---|---|
| Opaque server-side tokens over JWT | Instant revocation, per-device listing, no key-rotation fallout |
| Redirect-after-auth for SaaS routing | Does not leak which organizations exist before authentication |
| RLS as backstop to hand-written `organization_id` filters | One forgotten `WHERE` must not become a cross-organization breach |

## Anti-patterns

- Leaving Nalix `TransportOptions.AllowTofu` at its default (`true`) in Nx clients.
- Taking `organization_id`, `account_id` or role from the request payload.
- Global singletons/caches keyed only by user or room id.
- Push payloads with message text; logging tokens, ID tokens, or full emails.
- A second REST API "just for admin"; admin commands are Nalix packets too.
- Shipping R2 / FCM / APNs data flows without the cross-border dossier.

## Detail reference — load when needed

| Trigger | Reference file |
|---|---|
| Session tokens, devices, invites/provisioning, roles/permissions, isolation SQL rules | `reference/sessions-provisioning-authz.md` |
| SaaS routing, self-host compose, TLS, backups, upgrades | `reference/deployment-topologies.md` |
| Vietnam PDP Law 91/2025 + Decree 356/2025, residency, retention, breach response | `reference/vietnam-pdp-compliance.md` |

## Verified Nalix facts used here (re-verify before coding)

- `UseSecureConnections(string? certificatePath = null)` (`Nalix.Hosting`) maps handshake + PoW + system control and loads the server identity via `ICertificateStore` (default `FileCertificateStore`). `HandshakeHandlers.ServerPublicKey` exposes the X25519 public key.
- `Nalix.SDK` `TransportOptions.ServerPublicKey` (hex X25519) pins identity; `AllowTofu` defaults to `true`.
- `IConnection.Level` (`PermissionLevel`) is the coarse authority used by `PermissionMiddleware`.
- `SessionHandlers` resume tokens are single-use (atomic consume).
- Browser WebSocket origins: set `NX_WS_ALLOWED_ORIGINS` (comma-separated exact origins, no wildcard, `http` only for loopback) on `Nx.Host`; native clients send no `Origin` and stay accepted; it is a Variable, not a Secret (`docs/deploy/admin-portal.md`).
