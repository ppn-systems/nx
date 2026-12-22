# Sessions, Provisioning, Roles & Isolation

## 1. Device sessions

Table `device_sessions` (all columns organization-scoped):
`organization_id, id, account_id, device_id, platform, device_name, token_hash (sha256), prev_token_hash,
prev_valid_until, created_at, last_seen_at, idle_expires_at, absolute_expires_at, revoked_at,
revoke_reason, revocation_epoch, last_ip, client_version, push_registration_id`.

Rules:
- Token = 32 bytes `RandomNumberGenerator`, base64url, prefixed `nxs_` (for secret scanners).
  Store `SHA-256(token)` only; compare hashes with `CryptographicOperations.FixedTimeEquals`.
- `device_id` = client-generated random UUID kept in secure storage; one active session per
  `(account_id, device_id)`; signing in again on the same device replaces the old session.
- Authenticate packet `{token, device_id, client_version}` runs after the Nalix handshake and `C2S/WireHello` negotiation succeed (never put `SessionToken` in `WireHello`). On success: rotate token, set `connection.Level` (§3), attach `(organization_id, account_id,
  device_session_id, revocation_epoch)` to the connection context. Verify in Nalix source how app
  state is attached (`IConnection.Attributes` exists; prefer a typed wrapper).
- Rotation overlap: `prev_token_hash` valid until `prev_valid_until` (60 s). Presenting a token that
  matches neither current nor valid previous, but matches an older retired hash (keep last 3) →
  revoke session, reason `TOKEN_REUSE`, audit, alert the user's other devices.
- Lifetimes: idle 30 d, absolute 90 d; TBD per-organization policy (schools may want shorter for shared PCs).
- Revocation triggers: user sign-out, admin "sign out device/all", account disable/delete,
  organization suspension, token reuse, role downgrade from admin (re-auth to
  drop elevated level). On revoke: bump `revocation_epoch`, find live connections for the session
  via `ConnectionHub` (verify lookup API in Nalix source), send `SessionRevokedEvent{reason}`, disconnect;
  also disconnect datagram connections tied to that stream connection.
- "Devices" screen: user lists own sessions and revokes any; admin can list/revoke any member's.
- Push registration is owned by the device session; revoking the session deletes the push token.

## 2. Provisioning & invites (no self sign-up)

- Paths: admin creates one account; bulk import (CSV/XLSX: email, display name, organization role, groups,
  class/campus/team tags); TBD v2: Google Workspace / Microsoft Graph directory sync; TBD later: SCIM
  (would need HTTP → conflicts with sidecar scope; must be re-decided explicitly).
- Account states: `invited → active → disabled → deleted (tombstone)`. Only `active` can sign in.
- Invite record: `organization_id, id, account_id, email_normalized, token_hash, expires_at (7 d), consumed_at,
  created_by`. Delivery: email (TBD provider) or link/QR shown to admin. The link only opens the app
  at the right server; it is not a credential by itself — sign-in with the matching email and password is still
  required.
- Auto-groups: organization admins define rules (class/campus/team attribute
  → channel membership); membership recomputed on attribute change. TBD: attribute source (import vs directory sync).
- Deprovision: disable → revoke all sessions immediately; messages remain (shown as "former member")
  per retention; personal data erasure on request per PDP (see compliance reference).

## 3. Roles & permissions

Organization roles (one per account): `owner`, `admin`, `member`, `guest` (TBD v1: restricted member with
explicit room invites only). Organization-level capability add-ons (assignable to any role):
`omni.agent`, `omni.supervisor`, `oversee` (read-only access to rooms in scope, every read audited), `compliance.export`.

Room roles: `owner`, `moderator`, `member`, `readonly` (announcement channels).

Mapping to Nalix `PermissionLevel` (coarse gate on `[PacketPermission]`):

| Nx state | `connection.Level` |
|---|---|
| Handshaked + `WireHello` negotiated, not authenticated | `ESTABLISHED` (only auth-adjacent packets) |
| Guest | `GUEST` |
| Member / agent | `USER` |
| Supervisor / oversee | `SUPERVISOR` |
| Organization admin / owner | `TENANT_ADMINISTRATOR` |
| SaaS operator tooling | `SYSTEM_ADMINISTRATOR` — never reachable via end-user sign-in; separate operator path (TBD) |

- Fine-grained checks: `Permission` enum (source-generated table, no reflection) evaluated by an
  `IAuthorizer.Check(ctx, Permission, roomId?)` in every handler that touches a room or admin
  object. Effective = organization role grants ∪ add-ons ∪ room role grants; guests capped.
- Admins do not implicitly read private channels/DMs. Reading content outside membership requires
  `oversee` and writes an audit row `(organization_id, actor, room_id, range, at)`.
- Every privileged mutation (role change, invite, disable, oversee read, export, retention change)
  writes `audit_log` (append-only, organization-scoped, retained per policy).
- Role changes take effect on the next packet: cache effective permissions per connection keyed by
  `(organization_id, account_id, perm_version)`; bump `perm_version` on change.

## 4. Organization isolation enforcement

- Schema: every table has `organization_id uuid NOT NULL`; PK `(organization_id, id)`; FKs include `organization_id`
  (prevents a row in organization A referencing organization B). Global tables are an explicit, reviewed allow-list
  (e.g. `organization`, `schema_migrations`; the SQL allowlist lives in `SqlTenantIsolationGuardTests`).
- SQL: every statement written with `WHERE organization_id = @organization_id` (or joins on `organization_id`). Repository
  methods take an `OrganizationId` strongly-typed struct as first parameter; there is no overload without it.
- RLS backstop: `ALTER TABLE ... ENABLE ROW LEVEL SECURITY; FORCE ROW LEVEL SECURITY;` policy
  `organization_id = current_setting('nx.organization_id')::uuid`. Each unit of work pins the setting with `SELECT set_config('nx.organization_id', $1, true);` (transaction-local).
  App DB role ≠ owner, no `BYPASSRLS`. Unset setting → `current_setting` error → fail closed.
  Migrations and cross-organization maintenance jobs use a separate role, never the request path.
- `OrganizationId` source: the authenticated connection context only. Packet payloads never carry `organization_id`.
- Identifiers: organization-scoped ids must not be guessable across organizations (Snowflake/UUIDv7 fine because
  isolation is enforced by `organization_id`, not by id secrecy).
- Object storage keys `{organizationId:N}/<folder>/{objectId:N}`; presign service re-checks room membership + organization before
  signing. Search index documents carry `organization_id`; queries always filter by it.
- Broadcasting: fan-out target sets are computed from organization-scoped membership; never broadcast to
  "all connections" except server-wide maintenance notices.
- Tests (required): for each repository, a two-organization fixture proving organization B cannot read/write organization A
  rows even when passing organization A ids; an RLS test that runs a query without `SET LOCAL` and expects
  failure.

## Audit log

- `audit_log` rows are written explicitly, in the same transaction as the identity change they describe (never from a trigger or a background job). `nx_app` has `SELECT, INSERT` only; there is no update or delete path.
- Rows hold identifiers only: actor, `target_kind` + `target_id` (`AuditTargetKind`: Member, DeviceSession, Role), optional `target_member_id`/`target_session_id`, and a small `detail_json`. Display names are joined from `member` at read time and never stored. No message text, passwords, tokens, hashes, emails or phone numbers.
- `detail_json` is built by `AuditDetail` (Utf8JsonWriter) from an allowlist: role slugs, permission node strings and integers (`priority`). Add a new detail shape there; never accept free text from a profile or request.
- The action enum is the single contract enum `Nx.Contracts.Identity.Audit.AuditAction` (stored as `smallint`).
- Reads go through `ListAuditLog` (`0x1030`/`0x1031`), gated by `compliance.audit.read` in `AuditLogService` (reply `Forbidden`, not a bare mutation result). Paging is keyset on `id` (UUIDv7, `id < BeforeId`, `ORDER BY id DESC`), limit clamped to 1..100, `HasMore` from a `Limit + 1` fetch. Never `OFFSET`, never a millisecond `created_at` cursor.

## Administration commands

Member administration lives in `MemberAdminService` (`IMemberAdminService`), exposed by `MemberAdminHandlers` (`0x1032–0x103B`). Disabled members and device sessions are visible only here; `ListOrganizationMembers` (`0x1018`) stays active-members-only.

| Opcode | Command | Permission | Reply |
|:--|:--|:--|:--|
| `0x1032` | `ListMembersForAdmin` | `organization.member.read` **and** (`organization.member.update` or `.disable`) | `ListMembersForAdminReply` |
| `0x1034` | `SetMemberDisabled` | `organization.member.disable` | `MutationResult` |
| `0x1036` | `UpdateMemberByAdmin` | `organization.member.update` | `MutationResult` |
| `0x1038` | `ResetMemberPassword` | `organization.member.update` | `MutationResult` |
| `0x103A` | `ListMemberDeviceSessions` | own: `session.manage_own`; other member: `organization.session.revoke_any` | `ListMemberDeviceSessionsReply` |

- **Guard order** for the three mutations, after the permission and payload checks: target not in the caller's organization → `NotFound`; target is the caller → `Invalid` (use the self-service packets); caller lacks strict priority authority (`RoleAuthorizationPolicy.HasStrictPriorityAuthority` over the target's highest role) → `Forbidden`. Checking only the packet permission would let an admin disable or reset an owner.
- **Permission rule for the list handlers:** `[RequirePermission]` answers a denial with `MutationResult`, so the two list handlers omit it and the service replies the typed reply with `Forbidden` (same as `AuditLogHandlers`). Every system role holds `organization.member.read` (the chat directory), so the admin list adds the update-or-disable requirement.
- **Last owner:** disabling the only active holder of the Owner system role returns `Conflict`. The store takes `FOR UPDATE` locks on all active owner rows (id order) inside the disable transaction, so two owners cannot disable each other concurrently.
- **Disable:** one transaction sets `status = Disabled`, revokes every session with `SessionRevokeReason.AccountDisabled` (token lookups removed) and inserts `AuditAction.MemberDisabled` (13). After commit each revoked live session is disconnected and its push devices invalidated. Re-enable (`MemberEnabled` = 14) only moves `Disabled → Active`. A request for the state the member already is in returns `Ok` and writes no audit row.
- **Admin edit:** same display-name and email validation as provisioning; an email used by another member is `Conflict` (also on the unique-index race). Audit `MemberUpdatedByAdmin` (15) has `detail_json = {"fields":[...]}` with the names of changed fields only, never values; no change → `Ok`, no row.
- **Password reset:** provisioning password policy and Nalix PBKDF2; one transaction sets the hash with `must_change_password = true`, revokes all sessions with `SessionRevokeReason.AdminRevoked`, and inserts `PasswordResetByAdmin` (16) with `detail_json = NULL`. The handler drops the packet's plaintext reference after capturing it; managed strings cannot be zeroed.
- **Device session list:** only sessions with `revoked_at IS NULL` and not past idle/absolute expiry, newest `last_seen_at` first, limit 100; `IsCurrent` marks the caller's own session. No token material is ever returned.
- Audit rows hold identifiers and field names only: no password, hash, email value or display name.
