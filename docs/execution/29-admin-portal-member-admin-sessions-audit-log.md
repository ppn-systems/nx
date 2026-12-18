# 29 — Admin portal: member administration, device sessions, audit log viewer

> **Type:** feat
> **Scope:** `wasm/admin` screens + `client/socket` request methods for the prompt 26 and 27 packets
> **Depends on:** 26, 27, 28
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/Nx.Admin.Tests/**`
> - `client/Nx.Socket/Abstractions/IIdentitySocketClient.cs`
> - `client/Nx.Socket/Session/SocketSession.Identity.cs`
> - `client/Nx.Socket/Identity/**`
> - `tests/client/Nx.Socket.Tests/**`
> - `.agents/skills/admin-portal/**`
> - `docs/execution/29-admin-portal-member-admin-sessions-audit-log.md`

## Context

Prompt 28 shipped the portal with sign-in, members and roles on the commands that already existed. Prompts 26 and 27 added the audit-log query and the administration commands on the server. This prompt wires them into the portal so an organization admin can lock an account, fix a member's name or email, reset a password, see and revoke a member's devices, and read the change history ("who did what"). No server or contract change.

## Findings

- Verified (prompt 26): `ListAuditLog` `0x1030` (`ActorMemberId`, `Action`, `TargetMemberId`, `FromUnixMs`, `ToUnixMs`, `BeforeId`, `Limit`) → `ListAuditLogReply` `0x1031` (`Status`, `Entries:AuditEntryWire[]`, `HasMore`); requires `compliance.audit.read`. Read the merged contracts in `contracts/Nx.Contracts.Identity/` before coding; if a name or field differs from this prompt, the merged contract wins.
- Verified (prompt 27): `ListMembersForAdmin` `0x1032/0x1033`, `SetMemberDisabled` `0x1034`, `UpdateMemberByAdmin` `0x1036`, `ResetMemberPassword` `0x1038`, `ListMemberDeviceSessions` `0x103A/0x103B`; `AuditAction` values 13–16.
- Verified: `RevokeDeviceSession` `0x1008` (`TargetMemberId`, `TargetDeviceSessionId`) and `IIdentitySocketClient.RevokeDeviceSessionAsync` already exist.
- Verified: the portal's session, permission gating, localization and test fakes come from prompt 28 — `wasm/Nx.Admin.Core/`, `tests/wasm/Nx.Admin.Tests/`.

## Tasks

1. **Socket client** — add to `IIdentitySocketClient` / `SocketSession.Identity.cs`, following the existing methods (`RequestPooledAsync` for replies, `SendMutationAsync` for mutations), with snapshot records under `client/Nx.Socket/Identity/`:
   - `ListMembersForAdminAsync()` → `(OpStatus, IReadOnlyList<AdminMemberSnapshot>)`
   - `SetMemberDisabledAsync(Guid memberId, bool disabled)` → `OpStatus`
   - `UpdateMemberByAdminAsync(Guid memberId, string displayName, string email)` → `OpStatus`
   - `ResetMemberPasswordAsync(Guid memberId, string newPassword)` → `OpStatus`
   - `ListMemberDeviceSessionsAsync(Guid memberId)` → `(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)`
   - `ListAuditLogAsync(AuditLogFilter filter)` → `(OpStatus, IReadOnlyList<AuditEntrySnapshot>, bool HasMore)`
   One test per method in `tests/client/Nx.Socket.Tests` named `<Method>_SendsFieldsAndMapsReply`.
2. **Members screen** (`/members`): when the session has `organization.member.read`, load from `ListMembersForAdminAsync` and add columns status (Hoạt động / Đã mời / Đã khoá), roles, last seen, active devices; add a status filter. Otherwise keep the prompt 28 list. Row actions, each shown only with its permission and never for the signed-in member's own row:
   - "Khoá tài khoản" / "Mở khoá" → `SetMemberDisabledAsync`, with a confirm dialog that says all devices will be signed out.
   - "Sửa" → name and email → `UpdateMemberByAdminAsync`; `Conflict` shows "Email đã được dùng".
   - "Đặt lại mật khẩu" → new password typed twice → `ResetMemberPasswordAsync`; the dialog says the member must change it at next sign-in and all devices will be signed out. Clear both fields after the call.
   - "Thiết bị" → opens `/members/{id}/sessions`.
   Map `Forbidden`, `Conflict`, `Invalid`, `NotFound` to distinct localized messages.
3. **Sessions screen** (`/members/{id}/sessions`, and `/sessions` for the signed-in member): table (device name, signed in at, last seen, "Thiết bị này" badge) from `ListMemberDeviceSessionsAsync`; "Đăng xuất thiết bị" calls `RevokeDeviceSessionAsync` and removes the row. Revoking the current session signs the portal out.
4. **Audit log screen** (`/audit`, navigation item "Nhật ký hoạt động", visible only with `compliance.audit.read`):
   - Filters: actor (member picker), action (dropdown of `AuditAction` names, localized), target member, from/to dates in the browser's time zone (default: last 7 days; "to" is exclusive end of day).
   - Table, newest first: time, actor name, a localized sentence built from action + target (for example "đã khoá tài khoản **Nguyễn An**", "đã sửa vai trò **support-lead**"), and an expandable detail row.
   - Detail rendering: parse `Detail` JSON with `System.Text.Json.JsonDocument` and show only known keys (`slug`, `priority`, `permissions`, `inherits`, `roles`, `fields`) as labelled lists; unknown keys are shown as plain escaped text. Never render it as HTML.
   - "Tải thêm" loads the next page with `BeforeId` = the last row's id while `HasMore` is true. Page size 50.
   - An unknown `AuditAction` number shows "Hành động #N" instead of failing.
5. **Localization:** add every new string to `Strings.resx` (vi-VN) and `Strings.en.resx`, including one sentence template per `AuditAction` value.
6. **Smoke script:** extend `wasm/Nx.Admin/e2e/smoke.mjs`: provision a member, lock it, check the status cell reads "Đã khoá", open `/audit`, check the newest row mentions the locked member and the owner as actor. Paste the output into the PR body.
7. **Skill:** add the three screens and their permission nodes to `.agents/skills/admin-portal/SKILL.md`.
8. **Tests** in `Nx.Admin.Tests`:
   - `MembersAdminScreenTests`: `OwnRow_HasNoLockEditOrResetActions`, `Lock_Ok_UpdatesRowStatus`, `Lock_Conflict_ShowsLastOwnerMessage`, `Edit_Conflict_ShowsEmailInUse`, `ResetPassword_Mismatch_DoesNotSend`, `ResetPassword_AfterCall_ClearsFields`, `WithoutMemberRead_UsesBasicList`.
   - `SessionsScreenTests`: `Revoke_Ok_RemovesRow`, `RevokeCurrent_SignsOut`.
   - `AuditLogScreenTests`: `DefaultFilter_IsLastSevenDays`, `LoadMore_SendsLastIdAsBeforeId`, `HasMoreFalse_HidesLoadMore`, `UnknownAction_ShowsNumberedFallback`, `Detail_UnknownKey_IsShownAsEscapedText`, `WithoutAuditRead_NavigationItemHidden`.

## Constraints

- No server, contract or manifest change. If a needed field is missing from the merged contracts, open a `blocked` issue.
- Administration only; all traffic through `client/Nx.Socket`; session storage rules of prompt 28 Task 5 unchanged (`admin-portal`, `do-not-do`).
- Hide a command when the session lacks its permission, and still handle `Forbidden` from the server: the server is the authority.
- Wrong fix: rendering `Detail` with `MarkupString` or `innerHTML`. It is data and must be escaped.
- Dialogs with typed input and requests in flight set the busy flag from prompt 28 Task 10c, so a silent update never discards typed input.
- Wrong fix: fetching all audit pages up front. Load one page per click.
- 2-line PPN Systems Apache-2.0 header on `.cs` files, explicit types (no `var`), no `Nx` type prefix (`csharp-aot`).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] In the smoke run, locking a provisioned member changes its status cell to "Đã khoá" and `/audit` shows a newest row with the owner as actor and that member as target.
- [ ] The signed-in member's own row shows none of the lock, edit or reset actions.
- [ ] `/audit` is not in the navigation and redirects to `/members` for a session without `compliance.audit.read`.
- [ ] `git grep -n "MarkupString" -- wasm` prints nothing.
- [ ] All tests named in Tasks 1 and 8 pass, and all `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`; `SMOKE PASSED` output is in the PR body.

## Verification

```pwsh
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build wasm/Nx.Admin/Nx.Admin.csproj -c Release
dotnet publish wasm/Nx.Admin/Nx.Admin.csproj -c Release -o artifacts/admin
dotnet test tests/wasm/Nx.Admin.Tests/Nx.Admin.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
node wasm/Nx.Admin/e2e/smoke.mjs
```

## Out of scope

- Deployment (prompt 30), audit export, retention settings.
- Channel-account and Zalo QR administration, organization settings, oversee viewer.
- New audited actions on the server.
