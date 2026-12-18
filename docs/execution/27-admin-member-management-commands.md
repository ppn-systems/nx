# 27 — Admin member management: full member list, disable/enable, admin edit, password reset, device session list

> **Type:** feat
> **Scope:** `server/identity` administration commands (shared: wire contracts + golden manifest, host composition)
> **Depends on:** 20, 26
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/IdentityOpCode.cs`
> - `contracts/Nx.Contracts.Identity/MemberStatus.cs`
> - `contracts/Nx.Contracts.Identity/AuditAction.cs`
> - `contracts/Nx.Contracts.Identity/AdminMemberWire.cs`
> - `contracts/Nx.Contracts.Identity/DeviceSessionWire.cs`
> - `contracts/Nx.Contracts.Identity/C2S/ListMembersForAdmin.cs`
> - `contracts/Nx.Contracts.Identity/C2S/SetMemberDisabled.cs`
> - `contracts/Nx.Contracts.Identity/C2S/UpdateMemberByAdmin.cs`
> - `contracts/Nx.Contracts.Identity/C2S/ResetMemberPassword.cs`
> - `contracts/Nx.Contracts.Identity/C2S/ListMemberDeviceSessions.cs`
> - `contracts/Nx.Contracts.Identity/S2C/ListMembersForAdminReply.cs`
> - `contracts/Nx.Contracts.Identity/S2C/ListMemberDeviceSessionsReply.cs`
> - `tests/contracts/Nx.Contracts.Tests/**`
> - `server/Nx.Domain/Identity/**`
> - `server/Nx.Abstractions/Identity/**`
> - `server/Nx.Abstractions/Persistence/IMemberDirectoryReader.cs`
> - `server/Nx.Abstractions/Persistence/IMemberCredentialStore.cs`
> - `server/Nx.Abstractions/Persistence/IDeviceSessionStore.cs`
> - `server/Nx.Application/**`
> - `server/Nx.Infrastructure/Persistence/IdentitySql.cs`
> - `server/Nx.Infrastructure/Persistence/IdentityDataReaderMapper.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresIdentityStore.cs`
> - `server/Nx.Handlers/Identity/MemberAdminHandlers.cs`
> - `server/Nx.Handlers/Internal/IdentityWireMapper.cs`
> - `server/Nx.Host/Startup.cs`
> - `server/Nx.Host/Program.cs`
> - `tests/server/Nx.Application.Tests/MemberAdmin*Tests.cs`
> - `tests/server/Nx.Application.Tests/*.cs`
> - `tests/server/Nx.Server.TestDoubles/**`
> - `tests/server/Nx.Host.Tests/MemberAdminWebSocketIntegrationTests.cs`
> - `tests/server/Nx.Host.Tests/*WebSocketIntegrationTests.cs`
> - `.agents/skills/identity-and-deployment/**`
> - `docs/execution/27-admin-member-management-commands.md`

## Context

Member accounts are pre-provisioned by organization admins (no self sign-up), yet an admin today can only create a member and set roles. The permissions `organization.member.update`, `organization.member.disable` and `organization.session.revoke_any` exist but no packet uses the first two, and an admin cannot see disabled members or a member's devices. This prompt adds the five missing administration commands with their handlers, audit rows and tests. The browser admin portal (prompt 29) consumes them. Every mutation writes one audit row in the same transaction, using the audit model from prompt 26.

## Findings

- Verified: `member` has `status smallint`, `must_change_password boolean`, `email_normalized`, unique `(organization_id, email_normalized)` — `server/Nx.Infrastructure/Migrations/Scripts/0001_initial_schema.sql:50-80`. No migration is needed.
- Verified: `MemberStatus : short { Invited = 1, Active = 2, Disabled = 3 }` lives in Domain — `server/Nx.Domain/Identity/MemberStatus.cs`. Sign-in and session auth already reject non-active members with `IdentityAuthFailure.AccountDisabled` — `server/Nx.Application/Identity/IdentitySessionService.cs:109-111,259-261`.
- Verified: `SessionRevokeReason.AccountDisabled = 3` and `AdminRevoked = 2` exist — `contracts/Nx.Contracts.Identity/SessionRevokeReason.cs`.
- Verified: `IDeviceSessionStore.RevokeAllMemberSessionsAsync(org, member, reason, now, auditEntry)` returns the revoked session ids; live connections are closed with `_realtimeControl.DisconnectDeviceSessionAsync(...)` — `server/Nx.Abstractions/Persistence/IDeviceSessionStore.cs`, `IdentitySessionService.cs:411-416`.
- Verified: `IMemberCredentialStore.UpdateMemberPasswordAsync(org, member, newHash, mustChangePassword, auditEntry)` exists — `server/Nx.Abstractions/Persistence/IMemberCredentialStore.cs`.
- Verified: `IMemberDirectoryReader.ListActiveMembersAsync` returns only active members; `ListOrganizationMembers` (`0x1018`) exposes id, name, email, avatar only.
- Verified: the anti-escalation rule is `RoleAuthorizationPolicy.HasStrictPriorityAuthority(context.Permissions, targetCurrent.MaxPriority)` — `server/Nx.Application/Identity/OrganizationRbacService.cs:339`.
- Verified: permissions `organization.member.read`, `.update`, `.disable`, `organization.session.revoke_any` — `server/Nx.Domain/Identity/Permissions.cs:21-51`.
- Verified: identity opcodes `0x1020–0x1022` belong to prompt 20 and `0x1030–0x1031` to prompt 26. `0x1032–0x103B` are free.
- Suspected: password policy checks and PBKDF2 hashing for provisioning live in `MemberAccountService.ProvisionMemberAsync` (`server/Nx.Application/Identity/MemberAccountService.cs:~100-135`); reuse the same code path for the reset.

## Tasks

1. **`MemberStatus` moves to contracts** (no mirror enum): create `contracts/Nx.Contracts.Identity/MemberStatus.cs` as `public enum MemberStatus : byte { Invited = 1, Active = 2, Disabled = 3 }`, delete the Domain file, fix `using`s. SQL stays `smallint`: read `(MemberStatus)(byte)reader.GetInt16(i)`, write `(short)value`.
2. **`AuditAction`**: append `MemberDisabled = 13`, `MemberEnabled = 14`, `MemberUpdatedByAdmin = 15`, `PasswordResetByAdmin = 16`.
3. **Opcodes** in `IdentityOpCode`: `ListMembersForAdmin = 0x1032`, `ListMembersForAdminReply = 0x1033`, `SetMemberDisabled = 0x1034`, `UpdateMemberByAdmin = 0x1036`, `ResetMemberPassword = 0x1038`, `ListMemberDeviceSessions = 0x103A`, `ListMemberDeviceSessionsReply = 0x103B`. The three mutations reply with the common mutation result, exactly like `DeleteCustomRole` (`PacketReplies.ExecuteAuthenticatedMutationAsync`).
4. **Packets:**
   - `ListMembersForAdmin`: no fields. Reply: `0 Status:OpStatus`, `1 Members:AdminMemberWire[]`.
   - `AdminMemberWire`: `0 MemberId:Guid`, `1 DisplayName:String`, `2 Email:String`, `3 Status:MemberStatus`, `4 MustChangePassword:Boolean`, `5 RoleSlugs:String[]`, `6 LastSeenAtUnixMs:Int64`, `7 CreatedAtUnixMs:Int64`, `8 ActiveSessionCount:Int32`.
   - `SetMemberDisabled`: `0 TargetMemberId:Guid`, `1 Disabled:Boolean`.
   - `UpdateMemberByAdmin`: `0 TargetMemberId:Guid`, `1 DisplayName:String`, `2 Email:String`.
   - `ResetMemberPassword`: `0 TargetMemberId:Guid`, `1 NewPassword:String`.
   - `ListMemberDeviceSessions`: `0 TargetMemberId:Guid` (`Guid.Empty` = the caller). Reply: `0 Status:OpStatus`, `1 Sessions:DeviceSessionWire[]`.
   - `DeviceSessionWire`: `0 DeviceSessionId:Guid`, `1 DeviceName:String`, `2 CreatedAtUnixMs:Int64`, `3 LastSeenAtUnixMs:Int64`, `4 IsCurrent:Boolean`.
   - Append the seven packet lines to `wire-manifest.v1.txt`; `WireProtocol.Version` stays `1`.
5. **Service** `IMemberAdminService` (`server/Nx.Abstractions/Identity/`) implemented by `server/Nx.Application/Identity/MemberAdminService.cs`. Shared guards for the three mutations, in this order:
   - target not found in the caller's organization → `OpStatus.NotFound`;
   - target is the caller → `OpStatus.Invalid` (use the self-service packets instead);
   - caller lacks strict priority authority over the target's highest role → `OpStatus.Forbidden`.
   Methods:
   - `ListMembersAsync(context)`: requires `organization.member.read`; returns every member of the organization in any status, with role slugs and the count of non-revoked, non-expired sessions, ordered by `name_search`. One SQL statement or two; never one query per member.
   - `SetDisabledAsync(context, target, disabled)`: requires `organization.member.disable`.
     - Disable: refuse with `OpStatus.Conflict` when the target is the last active member holding the Owner system role. Otherwise, in one transaction, set `status = Disabled`, revoke all the target's sessions with `SessionRevokeReason.AccountDisabled`, and insert `AuditAction.MemberDisabled`. After commit, disconnect each revoked live session.
     - Enable: only from `Disabled` to `Active`, with `AuditAction.MemberEnabled`. Already in the requested state → `OpStatus.Ok` and no audit row.
   - `UpdateAsync(context, target, displayName, email)`: requires `organization.member.update`. Validate with the same rules provisioning uses (trimmed non-empty name, normalized email). Email already used by another member of the organization → `OpStatus.Conflict`. Audit `MemberUpdatedByAdmin` with detail `{"fields":["displayName","email"]}` listing only the names of the fields that changed, never their values. No change → `OpStatus.Ok` and no audit row.
   - `ResetPasswordAsync(context, target, newPassword)`: requires `organization.member.update`. Apply the provisioning password policy, hash with Nalix PBKDF2 exactly as provisioning does, set `must_change_password = true`, revoke all the target's sessions with `SessionRevokeReason.AdminRevoked`, audit `PasswordResetByAdmin`, all in one transaction; disconnect live sessions after commit. Clear the plaintext the same way `ChangeOwnPassword` does.
   - `ListDeviceSessionsAsync(context, target)`: the caller's own sessions always; another member's require `organization.session.revoke_any`, else `OpStatus.Forbidden`. Return only sessions with `revoked_at IS NULL` and not past `idle_expires_at`/`absolute_expires_at`, newest `last_seen_at` first, limit 100. `IsCurrent` is true for `context.DeviceSessionId`.
6. **Store:** add the SQL and store methods these need to `IdentitySql`, `PostgresIdentityStore` and `InMemoryIdentityStore` (extend `IMemberDirectoryReader`, `IMemberCredentialStore`, `IDeviceSessionStore`). Each mutation method takes its `AuditLogEntry` and commits it in the same transaction, like the existing ones.
7. **Handlers:** `server/Nx.Handlers/Identity/MemberAdminHandlers.cs`, `[PacketHandler("Nx.Identity.MemberAdmin")]`, one method per opcode, with `[PacketEncryption(true)]`, `[PacketTimeout(5_000)]`, `[RequirePermission(...)]` matching Task 5 (the device-session list uses `Permissions.SessionManageOwn`; the service enforces the cross-member rule), `[PacketRateLimit(30, 60)]` for the lists and `[PacketRateLimit(10, 60)]` for the mutations. Use `PermissionLevel.TENANT_ADMINISTRATOR` for the three mutations and `PermissionLevel.GUEST` for the lists, matching `OrganizationRbacHandlers`. Register handler and service in `Startup.cs` / `Program.cs`.
8. **Docs:** add an "Administration commands" section to the fitting reference file under `.agents/skills/identity-and-deployment/` (the guard order, last-owner rule, session revocation on disable and reset, audit actions 13–16).
9. **Tests:**
   - `MemberAdminServiceTests`: `SetDisabled_Self_ReturnsInvalid`, `SetDisabled_LastOwner_ReturnsConflict`, `SetDisabled_HigherPriorityTarget_ReturnsForbidden`, `SetDisabled_Member_RevokesSessionsAndWritesAudit`, `SetDisabled_AlreadyDisabled_WritesNoAudit`, `Update_DuplicateEmail_ReturnsConflict`, `Update_ChangedName_AuditListsFieldNamesOnly`, `ResetPassword_SetsMustChangeAndRevokesSessions`, `ListDeviceSessions_OtherMemberWithoutPermission_ReturnsForbidden`.
   - `MemberAdminStoreIntegrationTests` (PostgreSQL): `ListMembersForAdmin_ReturnsDisabledMembersWithRoleSlugs`, `SetMemberDisabled_OtherOrganizationTarget_ChangesNothing`, `ListDeviceSessions_ExcludesRevokedAndExpired`.
   - `MemberAdminWebSocketIntegrationTests`: `SetMemberDisabled_DisconnectsTargetAndBlocksSignIn` (the target's live connection receives `SessionRevoked` with reason `AccountDisabled`, and a new `SignInWithPassword` returns `IdentityAuthFailure.AccountDisabled`), `ResetMemberPassword_OldPasswordFails_NewPasswordRequiresChange` (`MustChangePassword = true` in the sign-in reply), `ListMembersForAdmin_AsPlainMember_ReturnsForbidden`.

## Constraints

- Every SQL statement filters by `organization_id` under forced RLS; a target id from another organization behaves as `NotFound` (`identity-and-deployment`, `testing`, `do-not-do`).
- Strict priority anti-escalation on every mutation. Wrong fix: checking only the packet permission, which lets an admin disable or reset an owner.
- Audit rows hold identifiers and field names only. Never log or audit a password, a hash, an email value or a display name.
- No `System.Security.Cryptography` in `server/`; use the Nalix PBKDF2 path already used for provisioning (`csharp-aot`).
- 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), no `Nx` type prefix.
- Do not add a `client_network` or any new column; no migration in this prompt.
- Before the final push run `git fetch origin master && git merge --no-edit origin/master` and re-run Verification.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `SetMemberDisabled` (`0x1034`, `Disabled = true`) by an owner on a member returns `OpStatus.Ok`; the member's row has `status = 3`; all its sessions have `revoked_at` set with `revoke_reason = 3`; one `audit_log` row has `action = 13` and `target_member_id` = the member.
- [ ] The same packet targeting the caller returns `OpStatus.Invalid`; targeting the last active owner returns `OpStatus.Conflict`; sent by a member without `organization.member.disable` returns `OpStatus.Forbidden`.
- [ ] `ResetMemberPassword` (`0x1038`) makes the old password fail sign-in and the new one succeed with `MustChangePassword = true`; one `audit_log` row has `action = 16` and `detail_json IS NULL`.
- [ ] `ListMembersForAdmin` (`0x1032`) returns a disabled member with `Status = Disabled` and its `RoleSlugs`.
- [ ] `git grep -n "enum MemberStatus" -- server` prints nothing.
- [ ] `wire-manifest.v1.txt` gains exactly the seven lines for `0x1032`, `0x1033`, `0x1034`, `0x1036`, `0x1038`, `0x103A`, `0x103B`; no existing line changes.
- [ ] All tests named in Task 9 pass, and all `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any client or portal code (`client/`, `app/`, `ui/`, `wasm/`).
- Deleting members, bulk import, organization settings, login-anomaly detection.
- Enforcing `must_change_password` on other packets.
