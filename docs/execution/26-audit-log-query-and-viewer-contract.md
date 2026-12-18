# 26 — Audit log: generic targets, change details, filtered keyset query and `ListAuditLog` packet

> **Type:** feat
> **Scope:** `server/identity` audit log (shared: wire contracts + golden manifest, SQL migration, host composition)
> **Depends on:** none (merge `origin/master` before the final push; prompts 16 and 20 also edit `Startup.cs`, `Program.cs` and the shared test files)
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/0010_audit_log_targets.sql`
> - `contracts/Nx.Contracts.Identity/IdentityOpCode.cs`
> - `contracts/Nx.Contracts.Identity/AuditAction.cs`
> - `contracts/Nx.Contracts.Identity/AuditTargetKind.cs`
> - `contracts/Nx.Contracts.Identity/AuditEntryWire.cs`
> - `contracts/Nx.Contracts.Identity/C2S/ListAuditLog.cs`
> - `contracts/Nx.Contracts.Identity/S2C/ListAuditLogReply.cs`
> - `tests/contracts/Nx.Contracts.Tests/**`
> - `server/Nx.Domain/Identity/AuditActionKind.cs`
> - `server/Nx.Domain/Identity/AuditLogEntry.cs`
> - `server/Nx.Domain/Identity/AuditLogListItem.cs`
> - `server/Nx.Domain/Identity/AuditLogQuery.cs`
> - `server/Nx.Abstractions/Persistence/IIdentityAuditReader.cs`
> - `server/Nx.Abstractions/Identity/IAuditLogService.cs`
> - `server/Nx.Application/Identity/**`
> - `server/Nx.Infrastructure/Persistence/IdentitySql.cs`
> - `server/Nx.Infrastructure/Persistence/IdentityDataReaderMapper.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresIdentityStore.cs`
> - `server/Nx.Handlers/Identity/AuditLogHandlers.cs`
> - `server/Nx.Handlers/Internal/IdentityWireMapper.cs`
> - `server/Nx.Host/Startup.cs`
> - `server/Nx.Host/Program.cs`
> - `tests/server/Nx.Application.Tests/AuditLog*Tests.cs`
> - `tests/server/Nx.Application.Tests/PostgresIdentityStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/StandaloneAuthAndRbacTests.cs`
> - `tests/server/Nx.Application.Tests/IdentitySessionServiceTests.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`
> - `tests/server/Nx.Server.TestDoubles/**`
> - `tests/server/Nx.Host.Tests/AuditLogWebSocketIntegrationTests.cs`
> - `tests/server/Nx.Host.Tests/*WebSocketIntegrationTests.cs`
> - `.agents/skills/identity-and-deployment/**`
> - `tests/server/Nx.Application.Tests/*.cs`
> - `docs/execution/26-audit-log-query-and-viewer-contract.md`

## Context

Organization admins need a change history: who did what, to whom, and when. Nx already writes an append-only `audit_log` row inside the same transaction as each identity change, but nothing exposes it: the reader has no filters or cursor and no packet reads it. Role changes also store no detail, so a row cannot say which role or which permissions changed. This prompt makes the log queryable over Nalix for holders of `compliance.audit.read`, adds a generic target and a small detail document, and keeps the log free of personal data and secrets. Later prompts add more audited actions (member disable, admin password reset, chat moderation, oversee); this one covers only actions that exist today.

## Findings

- Verified: table `audit_log(organization_id, id, actor_member_id, target_member_id, target_session_id, action smallint, detail_json jsonb, created_at)`, PK `(organization_id, id)`, index `(organization_id, created_at DESC)` — `server/Nx.Infrastructure/Migrations/Scripts/0001_initial_schema.sql:148-160`.
- Verified: FORCE RLS with policy `nx_audit_log_org_isolation`, and `nx_app` has `SELECT, INSERT` only — `0001_initial_schema.sql:501-510,633`.
- Verified: `AuditLogEntry.Create(...)` generates `Id = Guid.CreateVersion7()`; the record is documented as identifiers only, no PII — `server/Nx.Domain/Identity/AuditLogEntry.cs`.
- Verified: `AuditActionKind : short` has values 3, 4, 6, 7, 8, 9, 10, 11, 12 — `server/Nx.Domain/Identity/AuditActionKind.cs`.
- Verified: no caller passes `detailJson:` today (`git grep -n "detailJson:" server/` is empty), so `detail_json` is always NULL.
- Verified: `IIdentityAuditReader.ListAuditLogsAsync(organizationId, limit)` is used only by `PostgresIdentityStore`, `InMemoryIdentityStore` and `PostgresIdentityStoreIntegrationTests`; SQL at `server/Nx.Infrastructure/Persistence/IdentitySql.cs:319-326`.
- Verified: `Permissions.ComplianceAuditRead = "compliance.audit.read"` exists and is in two system roles — `server/Nx.Domain/Identity/SystemRoleCatalog.cs:77,117`.
- Verified: identity opcodes end at `0x101D`; `0x1020–0x1022` are taken by prompt 20 (push device registration); `0x1030–0x1031` are free — `contracts/Nx.Contracts.Identity/IdentityOpCode.cs`.
- Verified: handler pattern (`[PacketHandler]`, `[PacketOpcode]`, `[PacketPermission(PermissionLevel.GUEST)]`, `[PacketEncryption(true)]`, `[PacketRateLimit]`, `[PacketTimeout]`, `[RequirePermission]`, `_registry.TryBuildRequestContext`) — `server/Nx.Handlers/Identity/OrganizationRbacHandlers.cs:40-68`.
- Verified: migrations run in ordinal file-name order and are tracked per version, so `0010` may merge before `0006–0009` — `server/Nx.Infrastructure/Migrations/SqlMigrationRunner.cs:64-139`. Numbers `0006–0009` are reserved by prompts 16–19.
- Verified: `RequestContext` carries no client network address, so this prompt stores none.
- Suspected: the identity handlers are built from a factory tuple in `server/Nx.Host/Startup.cs:39`; read it and `Program.cs:115` to see how to register one more handler class and its service.

## Tasks

1. **Contract enums** (replace the Domain enum; no mirror):
   - Create `contracts/Nx.Contracts.Identity/AuditAction.cs`: `public enum AuditAction : byte` with `None = 0` and the existing values under the same names and numbers (`SessionRevoked = 3`, `TokenReuseDetected = 4`, `PasswordSignInSucceeded = 6`, `PasswordChanged = 7`, `MemberProvisioned = 8`, `CustomRoleUpserted = 9`, `CustomRoleDeleted = 10`, `MemberRolesUpdated = 11`, `OrganizationBootstrapped = 12`).
   - Create `AuditTargetKind.cs`: `public enum AuditTargetKind : byte { None = 0, Member = 1, DeviceSession = 2, Role = 3 }`.
   - Delete `server/Nx.Domain/Identity/AuditActionKind.cs` and replace every use with `AuditAction`. SQL stays `smallint`: read with `(AuditAction)(byte)reader.GetInt16(i)`, write with `(short)value`.
2. **Migration** `0010_audit_log_targets.sql` (idempotent, `IF NOT EXISTS`):
   - `ALTER TABLE audit_log ADD COLUMN IF NOT EXISTS target_kind smallint NOT NULL DEFAULT 0, ADD COLUMN IF NOT EXISTS target_id uuid;`
   - Backfill: `target_kind = 2, target_id = target_session_id` where `target_session_id IS NOT NULL`; else `target_kind = 1, target_id = target_member_id` where `target_member_id IS NOT NULL`. The backfill `UPDATE` runs as the migration role, not `nx_app`.
   - Indexes: `(organization_id, actor_member_id, id DESC)`, `(organization_id, action, id DESC)`, `(organization_id, target_member_id, id DESC)`.
   - Do not change grants or the RLS policy. `nx_app` must still have no `UPDATE` or `DELETE` on `audit_log`.
3. **Domain:**
   - `AuditLogEntry`: add `AuditTargetKind TargetKind` and `Guid? TargetId`. `Create(...)` gains optional `targetKind` and `targetId`; when they are omitted it derives them from `targetSessionId` (kind `DeviceSession`) or else `targetMemberId` (kind `Member`).
   - `AuditLogQuery` (record): `MemberId? ActorMemberId`, `AuditAction Action` (`None` = any), `MemberId? TargetMemberId`, `DateTimeOffset? FromUtc`, `DateTimeOffset? ToUtc`, `Guid? BeforeId`, `int Limit`.
   - `AuditLogListItem` (record): `AuditLogEntry Entry`, `string ActorDisplayName`, `string TargetMemberDisplayName` (empty when unknown).
4. **Details for role actions** — add `server/Nx.Application/Identity/AuditDetail.cs`, a static helper that builds the JSON with `System.Text.Json.Utf8JsonWriter` (no reflection serializer):
   - `CustomRoleUpserted`: `{"slug":"…","priority":N,"permissions":["…"],"inherits":["…"]}`, `targetKind: Role`, `targetId:` the role id.
   - `CustomRoleDeleted`: `{"slug":"…"}`, target as above.
   - `MemberRolesUpdated`: `{"roles":["slug", …]}`.
   - Pass these from `OrganizationRbacService` at the three existing `AuditLogEntry.Create` calls. Other actions keep `detailJson: null`.
   - The helper accepts only role slugs, permission node strings and integers. It has no overload that takes a free string from a member profile, a password, a token or a message.
5. **Reader:** replace `ListAuditLogsAsync` with
   `Task<IReadOnlyList<AuditLogListItem>> ListAuditLogAsync(OrganizationId organizationId, AuditLogQuery query, CancellationToken ct = default);`
   - SQL in `IdentitySql.ListAuditLog`: `WHERE a.organization_id = $1` plus optional filters written as `($n::uuid IS NULL OR …)`; `created_at >= From`, `created_at < To`; keyset `a.id < $BeforeId`; `ORDER BY a.id DESC LIMIT $Limit`.
   - `LEFT JOIN member` twice on `(organization_id, id)` for the actor and the target member display names. Every joined table is filtered by `organization_id`.
   - The store clamps `Limit` to `1..100`.
   - Update `InsertAuditLog` to write `target_kind` and `target_id`.
   - Update `InMemoryIdentityStore` and the existing integration test to the new method.
6. **Service:** `IAuditLogService` in `server/Nx.Abstractions/Identity/` with
   `Task<(OpStatus Status, IReadOnlyList<AuditLogListItem> Items, bool HasMore)> ListAsync(RequestContext context, AuditLogQuery query, CancellationToken ct = default);`
   implemented by `server/Nx.Application/Identity/AuditLogService.cs`:
   - returns `OpStatus.Forbidden` unless `context.Permissions.HasPermission(Permissions.ComplianceAuditRead)`;
   - returns `OpStatus.Invalid` when `FromUtc >= ToUtc` (both set) or `Limit < 1`;
   - asks the store for `Limit + 1` rows (cap `Limit` at 100 first) and sets `HasMore` when the extra row came back.
7. **Wire contracts:**
   - `IdentityOpCode.ListAuditLog = 0x1030`, `ListAuditLogReply = 0x1031`.
   - `C2S/ListAuditLog`: `0 ActorMemberId:Guid`, `1 Action:AuditAction`, `2 TargetMemberId:Guid`, `3 FromUnixMs:Int64`, `4 ToUnixMs:Int64`, `5 BeforeId:Guid`, `6 Limit:Int32`. `Guid.Empty` and `0` mean "not set".
   - `AuditEntryWire`: `0 Id:Guid`, `1 CreatedAtUnixMs:Int64`, `2 Action:AuditAction`, `3 ActorMemberId:Guid`, `4 ActorDisplayName:String`, `5 TargetKind:AuditTargetKind`, `6 TargetId:Guid`, `7 TargetMemberId:Guid`, `8 TargetDisplayName:String`, `9 Detail:String`.
   - `S2C/ListAuditLogReply`: `0 Status:OpStatus`, `1 Entries:AuditEntryWire[]`, `2 HasMore:Boolean`.
   - Append the two packet lines to `wire-manifest.v1.txt`. `WireProtocol.Version` stays `1` (additive).
8. **Handler:** `server/Nx.Handlers/Identity/AuditLogHandlers.cs`, `[PacketHandler("Nx.Identity.Audit")]`, method `HandleListAuditLogAsync(IPacketContext<ListAuditLog>)` with `[PacketPermission(PermissionLevel.GUEST)]`, `[PacketEncryption(true)]`, `[PacketRateLimit(30, 60)]`, `[PacketTimeout(5_000)]`, `[RequirePermission(Permissions.ComplianceAuditRead)]`. Map with a new `IdentityWireMapper.ToWireAuditEntries`. Register the handler and `AuditLogService` in `Startup.cs` / `Program.cs` the same way the RBAC handler and service are registered.
9. **Docs:** in `.agents/skills/identity-and-deployment/` add a short "Audit log" section to the most fitting reference file: explicit same-transaction writes, identifiers only, the detail allowlist, keyset on `id`, `compliance.audit.read`.
10. **Tests:**
    - `AuditLogServiceTests`: `ListAsync_WithoutAuditReadPermission_ReturnsForbidden`, `ListAsync_FromNotBeforeTo_ReturnsInvalid`, `ListAsync_MoreRowsThanLimit_SetsHasMore`.
    - `AuditLogStoreIntegrationTests` (PostgreSQL): `ListAuditLog_FilterByActor_ReturnsOnlyThatActor`, `ListAuditLog_FilterByAction_ReturnsOnlyThatAction`, `ListAuditLog_BeforeId_ReturnsOlderRowsOnly`, `ListAuditLog_OtherOrganization_ReturnsNoRows`, `AuditLog_UpdateOrDeleteAsAppRole_FailsWith42501`.
    - `AuditLogDetailTests`: `UpsertCustomRole_WritesSlugPriorityAndPermissions`, `SetMemberRoles_WritesRoleSlugs`.
    - `AuditLogWebSocketIntegrationTests`: `ListAuditLog_AsOwner_ReturnsProvisionedMemberEntryWithActorName`, `ListAuditLog_AsPlainMember_ReturnsForbidden`.
    - Update `BaselineSchemaMigrationTests` and `SqlTenantIsolationGuardTests` if they enumerate scripts, columns or SQL constants.

## Constraints

- Every SQL statement filters by `organization_id` under forced RLS; add the cross-org test above (`identity-and-deployment`, `testing`, `do-not-do`).
- The audit log never stores or returns message text, passwords, tokens, hashes, emails or phone numbers. Display names are joined at read time and are not stored in `audit_log`.
- Source generators only; no reflection JSON (`csharp-aot`). 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), no `Nx` type prefix, no `System.Security.Cryptography` in `server/`.
- Keyset pagination on `id` only (UUIDv7). Wrong fix: `OFFSET`, or a cursor on `created_at` in milliseconds, which skips rows that share a millisecond.
- Wrong fix: keeping `AuditActionKind` in Domain next to the contract enum. There must be one enum.
- Do not add client (`app/`, `client/`, `ui/`) code; the portal consumes this packet in prompt 29.
- Before the final push run `git fetch origin master && git merge --no-edit origin/master` and re-run Verification.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `ListAuditLog` (`0x1030`) sent by a session whose roles lack `compliance.audit.read` gets `ListAuditLogReply` with `Status = OpStatus.Forbidden` and `Entries.Length == 0`.
- [ ] After an owner provisions a member, `ListAuditLog` with `Action = MemberProvisioned` returns one entry whose `ActorDisplayName` is the owner's display name, `TargetKind = Member` and `TargetId` = the new member id.
- [ ] After `UpsertCustomRole`, the newest entry has `TargetKind = Role` and `Detail` containing the role slug and its permission nodes.
- [ ] With 3 entries and `Limit = 2`, the reply has 2 entries and `HasMore = true`; a second call with `BeforeId` = the last entry's `Id` returns the remaining entry and `HasMore = false`.
- [ ] `git grep -n "AuditActionKind" -- server tests` prints nothing.
- [ ] `wire-manifest.v1.txt` gains exactly the lines for `0x1030` and `0x1031`; no existing line changes.
- [ ] All tests named in Task 10 pass, and all `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- New audited actions (member disable/enable, admin edit, admin password reset: prompt 27; chat moderation, oversee, channel accounts: a later prompt).
- Client network address, retention purge job, export, tamper-evident hash chain.
- Any client or portal code.
