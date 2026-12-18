---
name: identity-and-deployment
description: >-
  Use when designing or changing Nx sign-in (Google / Microsoft Entra OIDC, PKCE, nonce,
  ID-token validation), the Tenant Registry registry contract (ITenantRegistry: org/account registration,
  server activation), Nx session tokens and device sessions, org-admin invites and
  provisioning, org/room roles and permissions, per-organization isolation (org_id in
  every table and query), SaaS org->node routing, self-host docker compose, server
  activation and keypair, the discovery document and "choose server" trust chain, TLS,
  backups, upgrades/protocol compatibility, or Vietnam PDP Law 91/2025 + Decree 356/2025
  obligations (consent, retention, breach notification, cross-border transfer).
---

# Identity, Tenancy, Standalone Auth & RBAC

Nx is completely standalone (no external tenant registry or central activation proof). A user exists only because an organization admin pre-provisioned them (with password or OIDC invite) inside an existing organization in PostgreSQL.

## Trust chain (memorize)

```
Client connects directly to WebSocket (`wss://host/ws/` or loopback `ws://`)
  └→ Unknown host: temporary `AllowTofu = true, PersistTofuKey = false` probe → `WireHello` → disconnect
       └→ SSH-style confirmation modal (`SHA256:<base64>` fingerprint) → user clicks Trust & Pin → `IKnownHostStore`
  └→ Known host: `AllowTofu = false`, `ServerPublicKey = pinnedKeyHex` (hard-fail on `HostKeyMismatch`)
       └→ Nalix handshake (X25519 EE+SE) → C2S/WireHello → S2C/WireHelloReply
            └→ Pre-provisioned Email+Password (PBKDF2-HMAC-SHA512) or OIDC (Google/Entra)
                 └→ Nx issues opaque per-device session token + compiles 2-tier RBAC `EffectivePermissionSet`
```

## Non-negotiables — Sign-in

- Both **Email + Password** (`Nalix.Codec.Security.Hashing.Pbkdf2.Encoded`, HMAC-Keccak256) and **Google / Microsoft Entra OIDC** (PKCE S256 + connection-bound nonce) are supported.
- **Pre-provisioned invariant:** Organizations are created via `ServerBootstrapService` / System Admin; members MUST already exist (active password account or pending invite) inside that organization. Never auto-create members by email domain.
- Constant-time dummy password verification runs on unknown org/email to prevent account enumeration.
- Native clients (Windows, macOS, Android, iOS) use authorization code + **PKCE S256** via the system browser (never an embedded WebView). Send `state` and a **server-issued nonce**.
- Nonce is minted by the Nx server over the pre-auth Nalix connection, single-use, bound to that connection, TTL 5 min. Reject an ID token whose `nonce` is missing, unknown, reused, or bound to another connection.
- The server validates every ID token itself via `IOidcTokenVerifier`: signature via the provider JWKS (cache by `kid`, refetch on unknown `kid` with rate limit), `alg` allow-list (RS256 only), `iss`, `aud` ∈ configured client IDs, `exp`/`nbf`/`iat` with ≤ 5 min skew. Never trust a client-side "validated" flag.
- Local sandbox: `SandboxOidcVerifier` (`IOidcTokenVerifier`) is strictly gated on `Environment == Development` and must be refused at startup in `Production`.
- Identity key is immutable: Google `(iss, sub)`; Entra `(tid, oid)`. Never key an account on `email`, `preferred_username`, or `upn` (mutable/unverified → account takeover).
- Entra: multi-tenant app; `iss` must equal `https://login.microsoftonline.com/{tid}/v2.0` with the `{tid}` matching the `tid` claim, and `tid` must be in the org's allowed tenant list.
- Google: require `email_verified=true`; when the org is bound to a Workspace domain, require `hd` ∈ the org's allowed domains (`hd` is the only trustworthy domain signal; email suffix is not).
- Only after IdP validation succeeds call Tenant Registry (org registered → account registered). Any Tenant Registry failure on a **new** sign-in = deny (fail closed).

## Non-negotiables — Tenant Registry registry

- Tenant Registry is an external, not-yet-built service. Code only against the abstract `ITenantRegistry` contract in `reference/tenant-registry-contract.md`. Use `InMemoryTenantRegistry` (`ITenantRegistry`) for local sandbox development (strictly gated on `Environment == Development`, refused at startup in `Production`) and a scenario-driven fake for tests; never a hard-coded "allow".
- Outbound calls only (HTTPS, server-authenticated with the activation key). Per-call timeout 3 s, one jittered retry for idempotent reads, circuit breaker.
- Cache positives (org 10 min, account 5 min), negatives 60 s, never cache `UNAVAILABLE`.
- Tenant Registry unreachable: new sign-ins and new devices denied; existing sessions continue within a grace window. TBD: grace length (proposal 24 h SaaS / 72 h self-host).
- `SUSPENDED`/`NOT_REGISTERED` for an org or account observed at any time → revoke all its sessions and disconnect live connections.

## Non-negotiables — Sessions

- Nx session token = opaque 256-bit CSPRNG value, one per device; server stores only its SHA-256 hash with `(org_id, account_id, device_id)`. No JWT session tokens (cannot be revoked without a server lookup anyway).
- Rotate on every authenticate; previous token honored ≤ 60 s for lost replies; reuse after that = theft → revoke that device session.
- Idle expiry 30 d, absolute 90 d (TBD: per-org policy override). Revocation must disconnect live connections immediately (stream **and** any datagram connections of the same stream).
- Nalix session *resume* (transport reconnect) is not authentication: on resume re-check the device session's revocation epoch before restoring `connection.Level`.
- Client stores the token in OS secure storage (DPAPI / Keychain / Android Keystore).

## Non-negotiables — Tenancy & authorization

- Every table carries `org_id`; PKs and FKs are composite `(org_id, id)`; every SQL statement filters `org_id = @org_id`. `org_id` comes from the authenticated connection context, never from a packet field.
- Defense in depth: PostgreSQL RLS with `FORCE ROW LEVEL SECURITY`, app role is not table owner, `SET LOCAL nx.org_id` per transaction. Missing org context = zero rows / exception, never "all orgs".
- In-memory caches, rate-limit buckets, search indexes, object-storage keys (`{org_id}/...`) and broadcast fan-out are all org-scoped.
- Coarse gate: Nalix `[PacketPermission(PermissionLevel.X)]` (verified enum: `NONE, POW_VERIFIED, ESTABLISHED, OBSERVER, GUEST, READ_ONLY, USER, SUPERVISOR, TENANT_ADMINISTRATOR, SYSTEM_ADMINISTRATOR, OWNER`). Fine-grained org/room permission checks happen in the handler/service, always server-side.
- Accounts are created only by org admins (single, bulk import, TBD directory sync). Invites are single-use, hashed, 7-day expiry, bound to the invited email + first IdP identity.

## Non-negotiables — Deployment

- One org lives entirely on one node. SaaS keeps an org→node map; clients learn their home node after sign-in (redirect with handoff ticket) and cache it. Keep a backplane seam (interface), do not build it.
- Self-host = one docker compose: `Nx.Host` (`server/Nx.Host`, Native AOT), `Nx.Sidecar` (`satellites/Nx.Sidecar`), `Nx.Connector.Zalo`, `Nx.Connector.Messenger`, PostgreSQL, SeaweedFS (or local disk), plus a TLS reverse proxy. Server must be activated with Tenant Registry before it serves sign-ins.
- HTTP sidecar (`Nx.Sidecar`) serves only: Facebook webhooks, file presign/upload/download, discovery document (`/.well-known/nx-chat`). Any other HTTP endpoint is a violation.
- Server X25519 identity key and activation proof are crown jewels: persisted volume, included (encrypted) in backups, rotation = re-activation.
- Discovery doc advertises `wire_protocol_version` (must match `WireProtocol.Version` via exact `==`); `C2S/WireHello` → `S2C/WireHelloReply` rejects mismatches (`WireHelloStatus.VersionMismatch` + `RequiredVersion` + disconnect) and clients show "update required". Wire changes are additive (new opcodes), never field reorders.
- Backups: PostgreSQL PITR (base backup + WAL archive) + object-store versioning, encrypted, restore-tested. Migrations are forward-only expand/contract, run under an advisory lock.

## Decisions (one-line rationale)

| Decision | Rationale |
|---|---|
| Server redeems/validates IdP tokens, client never asserts identity | Client is untrusted; uniform path for all 4 platforms (Windows, macOS, Android, iOS) |
| Opaque server-side tokens over JWT | Instant revocation, per-device listing, no key-rotation fallout |
| Redirect-after-auth for SaaS routing | Does not leak which orgs exist before authentication |
| RLS as backstop to hand-written `org_id` filters | One forgotten `WHERE` must not become a cross-org breach |
| Tenant Registry root key pinned in client, not TOFU | Blocks fake servers posing as a school's server |
| Fail closed on Tenant Registry outage for new sign-ins | Registration is the licence and anti-fraud gate |

## Anti-patterns

- Matching an IdP login to an account by email after the first bind; trusting `email` from Entra.
- `ValidateIssuer=false` "because Entra multi-tenant" without the `tid`/allow-list checks.
- Accepting an ID token minted for another app (`aud` unchecked) or `alg=none`/HS256.
- Leaving Nalix `TransportOptions.AllowTofu` at its default (`true`) in Nx clients.
- Taking `org_id`, `account_id` or role from the request payload.
- Global singletons/caches keyed only by user or room id.
- Push payloads with message text; logging tokens, ID tokens, or full emails.
- A second REST API "just for admin"; admin commands are Nalix packets too.
- Shipping R2 / FCM / APNs / IdP data flows without the cross-border dossier.

## Detail reference — load when needed

| Trigger | Reference file |
|---|---|
| OIDC flows per platform, claim checks, JWKS caching, account binding | `reference/oidc-signin.md` |
| `ITenantRegistry` methods, payloads, error codes, caching, outage behaviour | `reference/tenant-registry-contract.md` |
| Session tokens, devices, invites/provisioning, roles/permissions, isolation SQL rules | `reference/sessions-provisioning-authz.md` |
| SaaS routing, self-host compose, activation, discovery doc, TLS, backups, upgrades | `reference/deployment-topologies.md` |
| Vietnam PDP Law 91/2025 + Decree 356/2025, residency, retention, breach response | `reference/vietnam-pdp-compliance.md` |

## Verified Nalix facts used here (re-verify before coding)

- `UseSecureConnections(string? certificatePath = null)` (`Nalix.Hosting`) maps handshake + PoW + system control and loads the server identity via `ICertificateStore` (default `FileCertificateStore`). `HandshakeHandlers.ServerPublicKey` exposes the X25519 public key.
- `Nalix.SDK` `TransportOptions.ServerPublicKey` (hex X25519) pins identity; `AllowTofu` defaults to `true`.
- `IConnection.Level` (`PermissionLevel`) is the coarse authority used by `PermissionMiddleware`.
- `SessionHandlers` resume tokens are single-use (atomic consume). Activation-proof signature algorithm: **ECDSA P-256 (`ECDsa` + SHA-256)** from .NET BCL (Native AOT-safe across server and all 4 client platforms).
- Browser WebSocket origins: set `NX_WS_ALLOWED_ORIGINS` (comma-separated exact origins, no wildcard, `http` only for loopback) on `Nx.Host`; native clients send no `Origin` and stay accepted; it is a Variable, not a Secret (`docs/deploy/admin-portal.md`).
