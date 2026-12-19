# 175 — Let organization admins switch typing and read receipts on or off from the admin portal (get/set packets, audited, portal settings page) and remove the dead per-user read-receipt toggle

> **Coordinator decisions (binding):**
> - Owner directive: never abbreviate "Org". Every NEW identifier, file, test, SQL object, resx key or packet name spells "Organization". Do not rename existing `Org*` names: prompt 180 does that.
> - **D1–D10 are accepted as written.**
> - **Numbers:** opcodes `0x1050`–`0x1052`, `AuditAction` 42 and 43, and no migration.
> - **`SendReadReceipts`:** removing the per-user toggle is approved, and `MarkRead` becomes unconditional. Deleting the `SettingsReadReceiptsLabel` resx key from both files is an approved exception to append-only.
> - **Start condition:** only after PR #232 (170) is on master. Branch from that master and merge origin/master often, never rebasing. 165 (PR #235) edits the same `AuditAction`, manifest and portal resx lines; keep both sides.
> - **Architecture budgets:** never raise one, and add no new partials on pinned types.


> **Coordinator decisions (binding):**
> - **D1–D10 are accepted as written** unless the owner overrules them in review; record the outcome in the PR description.
> - **Numbers:**
>   - opcodes **`0x1050`** (`GetOrganizationChatSettings`), **`0x1051`** (`GetOrganizationChatSettingsReply`), **`0x1052`** (`SetChatReceiptsEnabled`, reply `MutationResult`); `0x1053` stays unused;
>   - `AuditAction` **`42`** (`ChatReceiptsEnabled`) and **`43`** (`ChatReceiptsDisabled`); `41` is reserved for 165;
>   - **no migration** (`organization.chat_receipts_enabled` is created by 170's `0011`; `0012` belongs to 171; `0013` stays unused).
>   Do not renumber without a coordinator comment.
> - **Start condition:** start only after prompt 170 (PR #232) has merged to `origin/master`. Verify with `git grep -n ChatReceiptsEnabled origin/master -- server/Nx.Domain/Identity/OrganizationRecord.cs`; if it prints nothing, STOP and open a `blocked` issue. 164 is already merged. 165 may or may not be: if it is not, expect a merge conflict in the `AuditAction` line of `wire-dto-manifest.v1.txt`, and keep both sides.
> - **Architecture budgets** (issue #211 rule):
>   - no new partials on pinned types, no new `SocketWorkspaceSession*.cs`, no new `WorkspaceViewModel*.cs`;
>   - never raise a numeric budget in `tests/architecture/**`, and edit no architecture test file at all (nothing here needs a registration);
>   - the only pinned file touched is `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`, and it must get shorter, not longer.
> - **Standard Nalix only:** `[PacketRateLimit]`, `[RequirePermission]` and the existing middleware. No custom limiter, cache or push for this switch.
> - **Merging:** merge `origin/master` often and never rebase. On every conflict keep BOTH sides (both opcode constants, both manifest lines, both resx key blocks).

> **Decisions (D1–D10 are recommended defaults; the owner may overrule them before or during review):**
> - **D1 — a new get/set pair; nothing existing can be reused.** Verified on `origin/master` and on `origin/feat/170-internal-chat-typing-and-read-receipts`: there is no organization-settings packet and no wire field that carries `chat_receipts_enabled` except `GetRoomReadStatesReply.ReceiptsEnabled` (a per-room, member-level read, not an admin read). New C2S `GetOrganizationChatSettings` (`0x1050`, no fields) with S2C `GetOrganizationChatSettingsReply` (`0x1051`: `Status`, `ChatReceiptsEnabled`) and C2S `SetChatReceiptsEnabled` (`0x1052`: `Enabled`, reply `MutationResult`). Both are implemented by handlers in this prompt, and each carries exactly one setting. AGENTS.md asks for individual per-verb write packets, so a later setting gets its own verb. Alternative not built: a full-state `SetOrganizationSettings` (a stale second admin tab could overwrite a field it never showed).
> - **D2 — permission: the existing `organization.settings.manage`.** `Permissions.OrganizationSettingsManage` (`server/Nx.Domain/Identity/Permissions.cs:54`) already exists in `AllNodes`, is used by no handler yet, is held by Owner (`*`) and Admin (`organization.*`) and by no other system role, and is not sensitive-explicit-only. Both packets require it (`[RequirePermission]` plus the service guard). Wrong fixes: `organization.member.update` or `organization.role.manage` (wrong blast radius, `MemberUpdate` must not imply it), or a new node (the node already exists).
> - **D3 — storage is reused, and the update plus its audit row commit together.** The column exists since 170's `0011`. A new `IOrganizationStore.SetChatReceiptsEnabledAsync` (the port goes from 4 to 5 methods, cap 9) runs `UPDATE organization ...` and `INSERT INTO audit_log` in one `OrganizationDbSession` transaction, the same shape as `PostgresOrgUnitStore` (`AuditLogWriter.InsertAuditLogAsync`). `organization` has no `organization_id` column and no RLS, so the two new SQL constants are filtered by `id` and must be added to the `s_globalSqlAllowlist` of `SqlTenantIsolationGuardTests` with a justification, exactly like `IdentitySql.GetOrganizationById`. `UpsertOrganization` is only called for a NEW organization (`ServerBootstrapService`), so it cannot overwrite the switch (verified; add no code for it).
> - **D4 — audit: two actions, ids only.** `AuditAction.ChatReceiptsEnabled = 42` and `ChatReceiptsDisabled = 43` (precedent: `MemberEnabled`/`MemberDisabled`), `AuditTargetKind.None`, no `detail_json`, so the row holds the actor member id and the action only. The setting itself is not personal data. Setting the value it already has returns `Ok` and writes no row (precedent: `OrgUnitService` D8). Alternative not built: one action plus a `{"enabled":bool}` detail (the portal sentence would need detail parsing).
> - **D5 — organization from the session, never the packet.** Neither packet carries an organization id. The service uses `RequestContext.OrganizationId` for the read and the write, so an admin of organization B can only ever change organization B (the cross-org test proves A is untouched).
> - **D6 — connected clients pick the change up through what 170 already does; no push, no new packet.** 170 reads the organization row on every `SetTyping`, `GetRoomReadStates` and read-receipt publish (`RoomPresenceService.ReceiptsEnabledAsync`, `RoomMessagingService.PublishReadReceiptAsync`; no cache anywhere), so typing and receipt pushes stop at the very next signal and `GetRoomReadStates` answers `ReceiptsEnabled = false` at the next room open. The desktop UI converges at its next `LoadReadStatesAsync` (room switch or reload). Known and accepted gap: a room that is already open keeps showing its last "Seen by" line until the member switches room. Alternative not built: a new `OrganizationChatSettingsChangedEvent` push (a second contract and a client subscription for a rare admin action, and the privacy outcome, no new activity leaking, is already enforced by the server at once). Follow-up if the owner wants the live refresh.
> - **D7 — portal: one `/settings` page, visible only with `organization.settings.manage`.** Nav item `Nav_Settings` (after `units`), `MainLayout.Redirect` sends `/settings` to the first allowed route without the node, exactly like `/audit` and `/channels`. The page holds one switch (a labelled checkbox using existing components) that says it governs BOTH typing indicators and read receipts, loads with `GetOrganizationChatSettings` on attach and on reconnect, saves immediately on change with one request in flight, shows a success toast, and puts the switch back to the last known server value with an error key on any failure. `AdminPermissions.SettingsManage` is added; `AccessNodes` is NOT changed (a member who only holds this node still cannot enter the portal, same as `UnitManage`).
> - **D8 — the per-user `UserPreferences.SendReadReceipts` toggle is removed, not hidden.** Correction to the premise: it is NOT wired to nothing. `WorkspaceViewModel.MarkRoomReadIfNeededAsync` skips `_session.MarkReadAsync` entirely when it is off (`ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs:1082`), and `SettingsViewModelTests` asserts that. `MarkRoomRead` advances `room_member.last_read_seq`, which is also the read cursor that clears unread on the member's other devices and (since 170 D4) the only source of receipts. So the toggle is a footgun (unread never clears on the server) and it contradicts 170 D6 ("one organization switch, no per-member opt-out"). Remove the property from `UserPreferences`, `WorkspacePreferences`, `SettingsViewModel` and its change handler, the settings row in `SettingsModalView.axaml`, and the label key `SettingsReadReceiptsLabel` (both resx files and the `LocalizationService` property; precedent for deleting dead keys: `OmnichannelSupportStatusRemovedTests`). `MarkRoomReadIfNeededAsync` then always calls `MarkReadAsync`. Old stored JSON that still has the property deserializes fine (no `UnmappedMemberHandling.Disallow` anywhere, verified). `SendTypingIndicator` stays: it is wired (`WorkspaceViewModel.Composer.cs:486`) and is a sender-side courtesy the server does not need to know about. Alternative not built: keep it hidden (dead code).
> - **D9 — rate limits and replies.** `GetOrganizationChatSettings` `[PacketRateLimit(30, 60)]`, `SetChatReceiptsEnabled` `[PacketRateLimit(20, 60)]` (same as the org-unit handlers), `[PacketEncryption(true)]`, `[PacketPermission(PermissionLevel.GUEST)]`, `[PacketTimeout(5_000)]`. The set handler replies through `PacketReplies.ExecuteAuthenticatedMutationAsync`. An unauthenticated session gets the standard rejection; a missing organization row is `OpStatus.NotFound`.
> - **D10 — scope of the switch is stated, not widened.** The switch keeps 170's meaning: off means no typing push, no read-receipt push, and empty `GetRoomReadStates`; the member's own cursor and unread counts are unaffected. This prompt changes no rule inside `RoomPresenceService` or `RoomMessagingService`.

> **Type:** feat
> **Scope:** `shared: organization chat privacy switch` (contracts/identity, `server/identity`, `client/socket`, `wasm/portal`, `ui/settings`)
> **Depends on:** 170 (PR #232, merged). **Conflict risk (not a dependency):** 165 also edits `IdentityOpCode.cs`, `AuditAction.cs`, both wire manifests, `Strings.resx` of the portal and `AuditText.cs`; 171 and later prompts append to the Avalonia resx files.
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/IdentityOpCode.cs`
> - `contracts/Nx.Contracts.Identity/AuditAction.cs`
> - `contracts/Nx.Contracts.Identity/C2S/GetOrganizationChatSettings.cs` (new)
> - `contracts/Nx.Contracts.Identity/C2S/SetChatReceiptsEnabled.cs` (new)
> - `contracts/Nx.Contracts.Identity/S2C/GetOrganizationChatSettingsReply.cs` (new)
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt` (only the `AuditAction` enum line)
> - `tests/contracts/Nx.Contracts.Tests/OrganizationChatSettingsContractTests.cs` (new)
> - `server/Nx.Abstractions/Identity/IOrganizationSettingsService.cs` (new)
> - `server/Nx.Abstractions/Persistence/Identity/IOrganizationStore.cs` (one method)
> - `server/Nx.Application/Identity/OrganizationSettingsService.cs` (new)
> - `server/Nx.Infrastructure/Persistence/Identity/IdentitySql.cs` (two constants)
> - `server/Nx.Infrastructure/Persistence/Identity/PostgresOrganizationStore.cs`
> - `server/Nx.Handlers/Identity/OrganizationSettingsHandlers.cs` (new)
> - `server/Nx.Host/Composition/IdentityComposition.cs`
> - `server/Nx.Host/Startup.cs`, `server/Nx.Host/Program.cs` (only the `organizationSettingsFactory` seam and the `MapHandlers` registration, modelled on `orgUnitFactory`; 170 edits both files, so merge carefully)
> - `tests/server/Nx.Server.TestDoubles/InMemoryIdentityStore.cs` (implement the new store method)
> - `tests/server/Nx.Application.Tests/SessionResumeCharacterizationTests.cs` (only the `CountingOrganizationStore` forwarder, compile-fix)
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs` (only two `s_globalSqlAllowlist` entries)
> - `tests/server/Nx.Application.Tests/OrganizationSettingsServiceTests.cs` (new)
> - `tests/server/Nx.Application.Tests/OrganizationSettingsStoreIntegrationTests.cs` (new)
> - `tests/server/Nx.Host.Tests/OrganizationSettingsWebSocketIntegrationTests.cs` (new)
> - `client/Nx.Socket/Abstractions/IOrganizationSettingsSocketClient.cs` (new)
> - `client/Nx.Socket/Abstractions/ISocketSession.cs` (one base interface)
> - `client/Nx.Socket/Session/SocketSession.OrganizationSettings.cs` (new partial; `SocketSession` is not pinned)
> - `tests/client/Nx.Socket.Tests/SocketSessionOrganizationSettingsTests.cs` (new)
> - `wasm/Nx.Web.ViewModels/Session/AdminPermissions.cs`
> - `wasm/Nx.Web.ViewModels/Screens/NavItem.cs`
> - `wasm/Nx.Web.ViewModels/Screens/AuditText.cs`
> - `wasm/Nx.Web.ViewModels/Screens/OrganizationSettingsScreen.cs` (new)
> - `wasm/Nx.Web/Pages/Settings.razor` (new)
> - `wasm/Nx.Web/Layout/MainLayout.razor` (only `Redirect()` and nothing else)
> - `wasm/Nx.Web/Resources/Strings.resx`, `wasm/Nx.Web/Resources/Strings.en.resx` (new keys appended at the end of both, same order)
> - `wasm/Nx.Web/wwwroot/css/layout.css` (one `a[href="settings"]` rule), `wasm/Nx.Web/wwwroot/img/nav-settings.svg` (new)
> - `wasm/Nx.Web/e2e/smoke.mjs` (one settings step)
> - `tests/wasm/Nx.Web.Tests/OrganizationSettingsScreenTests.cs` (new)
> - `tests/wasm/Nx.Web.Tests/ChannelsNavigationTests.cs` (only the full-permission expectation list, if it breaks)
> - `ui/Nx.UI.Core/Models/UserPreferences.cs` (delete `SendReadReceipts`)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspacePreferences.cs` (delete `SendReadReceipts`; fix the "eight workspace flags" summary count)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (ONLY the `if (_prefs.SendReadReceipts)` wrapper in `MarkRoomReadIfNeededAsync`; the file may only get shorter)
> - `ui/Nx.UI.ViewModels/Settings/SettingsViewModel.cs`, `ui/Nx.UI.ViewModels/Settings/SettingsViewModel.ChangeHandlers.cs` (delete the property, its two mappings and its handler)
> - `ui/Nx.UI.Components/Views/SettingsModalView.axaml` (delete the read-receipts row and one adjacent separator)
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs` (delete `SettingsReadReceiptsLabel` only)
> - `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs`, `tests/app/Nx.UI.Tests/WorkspacePreferencesTests.cs` (remove the read-receipt assertions)
> - `tests/app/Nx.UI.Tests/ReadReceiptsPreferenceRemovedTests.cs` (new)
> - `.agents/skills/admin-portal/SKILL.md` (screens table row, and the sentence listing the permission nodes copied into `AdminPermissions`)
> - `.agents/skills/chat-domain/SKILL.md` (only the "Read receipts (prompt 170)" bullet: add that admins flip the switch from the portal `/settings` page)

## Context

170 adds `organization.chat_receipts_enabled`, one switch that governs typing indicators and "seen by" receipts for the whole organization, but nothing can change it except an operator running SQL. The admin portal is where organization administration lives (AGENTS.md "Admin portal"), so this prompt adds the missing get/set packets, an audited server path guarded by the existing `organization.settings.manage` permission, and a settings page in `wasm/Nx.Web`. It also removes the per-user "send read receipts" toggle in the Avalonia settings, which looks like a privacy control but really disables the member's read cursor and contradicts 170's "no per-member opt-out" decision. The change reaches connected clients through the server checks 170 already makes on every signal, so no push is added.

## Findings

- Verified, no existing org-settings packet: `git grep -n -i "OrganizationSettings\|OrgSettings\|UpdateOrganization" origin/master -- contracts` and the same on `origin/feat/170-internal-chat-typing-and-read-receipts` find no contract. The Identity range on `origin/master` ends at `SetOrgUnitMembersReply = 0x1049` plus the pushes `0x1200`/`0x1202` (`contracts/Nx.Contracts.Identity/IdentityOpCode.cs`).
- Verified, free opcodes: checked with `git show <branch>:contracts/Nx.Contracts.Identity/IdentityOpCode.cs` and `git grep` over `docs/execution` and `contracts` on every `origin/*` branch: the highest Identity opcode anywhere is `0x104F` (165, `GetDataSubjectExportDownloadReply`), and nothing mentions `0x1050`–`0x105F`. 164 holds `0x1040`–`0x1049`, 165 holds `0x104A`–`0x104F`.
- Verified, free `AuditAction`: `origin/master` ends at `OrgUnitMembersChanged = 34`; 165 holds `35`–`41` (`DataSubjectErasureRequested = 41`); no branch uses `42` or above (`git show <branch>:contracts/Nx.Contracts.Identity/AuditAction.cs` over `git branch -r`).
- Verified, no migration needed: `0011_organization_chat_receipts.sql` (170) adds `organization.chat_receipts_enabled boolean NOT NULL DEFAULT true`; `0012_storage_object_recalled_index.sql` is 171's. `nx_app` already has `SELECT, INSERT, UPDATE, DELETE` on `organization` and `SELECT, INSERT` on `audit_log` (`server/Nx.Infrastructure/Migrations/Scripts/0001_baseline.sql:219-228`).
- Verified, the permission exists: `Permissions.OrganizationSettingsManage = "organization.settings.manage"` (`server/Nx.Domain/Identity/Permissions.cs:54`, also in `AllNodes` at `:133`), referenced by no handler or service. Owner has `*` and Admin has `"organization.*"` (`server/Nx.Domain/Identity/SystemRoleCatalog.cs:58,74`); Supervisor, Auditor, OmniAgent, Member and ReadOnly do not. `Permissions.IsSensitiveExplicitOnly` names only `compliance.oversee.read`.
- Verified, how the switch is read (on branch 170, which is what master will hold): `RoomPresenceService.ReceiptsEnabledAsync` calls `IOrganizationStore.GetOrganizationAsync` on every call (`server/Nx.Application/Chat/RoomPresenceService.cs:~152-161`), and `RoomMessagingService.PublishReadReceiptAsync` does the same (`:~341-359`). No cache. `OrganizationRecord.ChatReceiptsEnabled` defaults to `true`; `IdentitySql.GetOrganizationById` selects it as column 7.
- Verified, `UpsertOrganizationAsync` cannot clobber the switch: its only caller creates a new record when `GetOrganizationBySlugAsync` returned null (`server/Nx.Application/Identity/ServerBootstrapService.cs:~74-93`).
- Verified, `organization` is a global table: it has no `organization_id` column and no RLS policy (`0001_baseline.sql:45-53`; the baseline enables RLS only on tenant tables), and `SqlTenantIsolationGuardTests.s_globalSqlAllowlist` already lists `IdentitySql.UpsertOrganization`, `GetOrganizationById`, `GetOrganizationBySlug` with the reason "Global allowlisted organization table." (`tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs:16-26`).
- Verified, the template to copy for audit-in-the-same-transaction: `PostgresOrgUnitStore.CreateUnitAsync` opens `OrganizationDbSession.OpenAsync(this._dataSource, organizationId, ct)`, calls `AuditLogWriter.InsertAuditLogAsync(db, organizationId, AuditLogEntry.Create(...), ct)` and then `db.CommitAsync(ct)` (`server/Nx.Infrastructure/Persistence/OrgUnits/PostgresOrgUnitStore.cs:~140-160`).
- Verified, the template to copy for service, handler, composition and client: `OrgUnitService.Guard` (`server/Nx.Application/Identity/OrgUnitService.cs`), `OrgUnitHandlers` (`server/Nx.Handlers/Identity/OrgUnitHandlers.cs`: `ReplyAsync<TReply, TState>` helper and `PacketReplies.ExecuteAuthenticatedMutationAsync` for the status-only set), `IdentityComposition.CreateOrgUnitService` and the `orgUnitFactory` seam in `Startup.cs` (`:58,91,119,212-214,269`), `SocketSession.OrgUnits.cs` (`RequestAsync<TReply>` with `PacketFactory<T>.Acquire()`, and `SendMutationAsync<T>`), `IOrgUnitSocketClient`/`ISocketSession`.
- Verified, architecture facts that stay green: the identity port set is pinned to nine names and at most 9 methods each (`tests/architecture/Nx.Architecture.Tests/IdentityAndPushBoundaryTests.cs:~72-100`), `IOrganizationStore` has 4 methods today, `PostgresOrganizationStore` must stay a one-port class. Identity files must not name Push types.
- Verified, portal conventions: screens are plain classes in `wasm/Nx.Web.ViewModels/Screens` built from `Func<I…SocketClient?>` and `Func<string, bool> can` (`OrgUnitsScreen`), pages hand the screen `Session.Client as I…SocketClient` and `Session.Can` and report `Updates.SetBusyAsync(...)` (`wasm/Nx.Web/Pages/Units.razor:133-145`); nav entries live in `NavItem.For` (`Nx.Web.ViewModels/Screens/NavItem.cs`); route guards in `MainLayout.Redirect()` (`wasm/Nx.Web/Layout/MainLayout.razor:113-135`); every audited action needs `Audit_Name_{N}` and `Audit_Sentence_{N}` in both resx files and an entry in `AuditText.KnownActions`; `LocalizationParityTests` and the Razor-key test fail on a missing key. `AdminPermissions.AccessNodes` does not contain `UnitManage`, so the access gate is unchanged by management-only nodes.
- Verified, the Avalonia toggle is wired, not dead: `WorkspaceViewModel.cs:1082` (`if (_prefs.SendReadReceipts) await _session.MarkReadAsync(...)`), mapped at `WorkspacePreferences.cs:45`, persisted at `SettingsViewModel.cs:660,712`, handler at `SettingsViewModel.ChangeHandlers.cs:46`, row at `SettingsModalView.axaml:~735-742`, label `SettingsReadReceiptsLabel` at `Strings.resx:645`/`Strings.en.resx:645` and `LocalizationService.Strings.cs:347`. `SettingsViewModelTests.cs:~335-341` asserts that turning it off stops `MarkReadAsync`. The tests that reference it: `SettingsViewModelTests.cs`, `WorkspacePreferencesTests.cs`.
- Verified, `SendTypingIndicator` is wired (`WorkspaceViewModel.Composer.cs:~486`) and stays.
- Verified, line budget: `WorkspaceViewModel.cs` is capped in `WorkspaceViewModelStructureTests` (`["WorkspaceViewModel.cs"] = 1201`, total `3840`, violation only when the value is exceeded). Removing the `if` wrapper removes three lines.
- Suspected: `Nalix` serialises a single `bool` property on a packet like the other packets in this range (170's `SetTyping.IsTyping`). Confirm with the round-trip test in Task 1.5; if it fails, STOP and open a `blocked` issue.
- Suspected: the portal `MembersScreen`/`AuditLogScreen` tests construct `NavItem.For` expectation lists that include every permission; adding `settings` changes `ChannelsNavigationTests` line ~37 (`["members", "roles", "units", "channels", "audit", "sessions"]`). Update only that expectation, inserting `"settings"` after `"units"`, and only if the set used there contains `organization.settings.manage`.

## Tasks

1. **Contracts** (`contracts/Nx.Contracts.Identity`; 2-line PPN header, `[Packet]`, `[GenerateFormatter]`, `[SerializePackable(SerializeLayout.Explicit)]`, `IPacketStaticOpcode`, modelled on `C2S/GetPrivacyNoticeStatus.cs`, `C2S/DeleteOrgUnit.cs`, `S2C/GetPrivacyNoticeStatusReply.cs`).
   1. `IdentityOpCode.cs`: after `SetOrgUnitMembersReply` (or after 165's last constant if it has merged) add `GetOrganizationChatSettings = 0x1050`, `GetOrganizationChatSettingsReply = 0x1051`, `SetChatReceiptsEnabled = 0x1052`, each with a `/// <summary>`. No reply opcode for the set.
   2. `C2S/GetOrganizationChatSettings.cs`: no fields.
   3. `C2S/SetChatReceiptsEnabled.cs`: `[SerializeOrder(0)] public bool Enabled { get; set; }`, summary "Replies with `MutationResult`".
   4. `S2C/GetOrganizationChatSettingsReply.cs`: `0:Status:OpStatus`, `1:ChatReceiptsEnabled:Boolean`. Invariant documented in the summary: on any `Status != Ok` the flag is `false` and must be ignored.
   5. `AuditAction.cs`: `ChatReceiptsEnabled = 42`, `ChatReceiptsDisabled = 43`, each with a summary ("An administrator turned typing indicators and read receipts on/off for the organization."). Change no existing value.
   6. Golden manifests: regenerate by running the golden tests and copying the printed diff, not by hand. Expected additions only: three lines in `wire-manifest.v1.txt` in opcode order (`0x1050 Nx.Contracts.Identity.C2S.GetOrganizationChatSettings | `, `0x1051 Nx.Contracts.Identity.S2C.GetOrganizationChatSettingsReply | 0:Status:OpStatus | 1:ChatReceiptsEnabled:Boolean`, `0x1052 Nx.Contracts.Identity.C2S.SetChatReceiptsEnabled | 0:Enabled:Boolean`) and `| ChatReceiptsEnabled=42 | ChatReceiptsDisabled=43` appended to the `AuditAction` enum line of `wire-dto-manifest.v1.txt`. `WireProtocol.Version` stays `1`.
   7. `OrganizationChatSettingsContractTests` (names are binding, see Tests).
2. **Server** (`server/`).
   1. `Nx.Abstractions/Identity/IOrganizationSettingsService.cs`: `Task<(OpStatus Status, bool ChatReceiptsEnabled)> GetChatSettingsAsync(RequestContext context, CancellationToken ct = default)` and `Task<OpStatus> SetChatReceiptsEnabledAsync(RequestContext context, bool enabled, CancellationToken ct = default)`.
   2. `IOrganizationStore.SetChatReceiptsEnabledAsync(OrganizationId organizationId, MemberId actorId, bool enabled, DateTimeOffset nowUtc, CancellationToken ct = default) : Task<OpStatus>`: `Ok` when the stored value now equals `enabled` (changed or already equal), `NotFound` when the organization row does not exist. Summary states "writes one audit row only when the value changed".
   3. `IdentitySql.cs`: add `SetOrganizationChatReceipts` = `UPDATE organization SET chat_receipts_enabled = $2 WHERE id = $1 AND chat_receipts_enabled <> $2 RETURNING id;` and `OrganizationExists` = `SELECT 1 FROM organization WHERE id = $1;`. Add both to `s_globalSqlAllowlist` in `SqlTenantIsolationGuardTests` with the reason "Global organization table (no organization_id column); filtered by id taken from the session context."
   4. `PostgresOrganizationStore.SetChatReceiptsEnabledAsync`: open `OrganizationDbSession.OpenAsync(this._dataSource, organizationId, ct)` (note: the class currently uses `_dataSource` without `this.`; match the local file style), run `SetOrganizationChatReceipts`; when it returns a row, insert `AuditLogEntry.Create(organizationId, actorId, enabled ? AuditAction.ChatReceiptsEnabled : AuditAction.ChatReceiptsDisabled, nowUtc)` with `AuditLogWriter.InsertAuditLogAsync`, `CommitAsync`, return `Ok`; when it returns no row, run `OrganizationExists` and return `Ok` (already equal, nothing committed that matters) or `NotFound`. No audit row on the unchanged path. `PostgresOrganizationStore` must still implement exactly one `Nx.Abstractions` port.
   5. `Nx.Application/Identity/OrganizationSettingsService.cs` (sealed, ctor `(IOrganizationStore store, TimeProvider time)`): both methods guard first (`context.OrganizationId.IsEmpty || context.MemberId.IsEmpty` is `Unauthorized`; `context.Permissions.HasPermission(Permissions.OrganizationSettingsManage)` false is `Forbidden`), then `Get` reads `GetOrganizationAsync(context.OrganizationId)` (`null` is `(NotFound, false)`) and `Set` calls the store with `context.OrganizationId`, `context.MemberId`, `this._time.GetUtcNow()`. No logging of ids beyond what exists; add no `[LoggerMessage]`.
   6. `Nx.Handlers/Identity/OrganizationSettingsHandlers.cs` (`[PacketHandler("Nx.Identity.OrganizationSettings")]`, `internal` constructor `(IOrganizationSettingsService service, ConnectionRegistry registry)`), two methods with `[PacketOpcode]`, `[PacketPermission(PermissionLevel.GUEST)]`, `[PacketEncryption(true)]`, `[PacketRateLimit(30, 60)]` (get) / `(20, 60)` (set), `[PacketTimeout(5_000)]`, `[RequirePermission(Permissions.OrganizationSettingsManage)]`. Get replies through a private `ReplyAsync<GetOrganizationChatSettingsReply, ...>` like `OrgUnitHandlers.ReplyListAsync`, with `Unauthorized` when `TryBuildRequestContext` fails; set uses `PacketReplies.ExecuteAuthenticatedMutationAsync` exactly like `HandleDeleteOrgUnitAsync`.
   7. `IdentityComposition.CreateOrganizationSettingsService(IOrganizationStore store, TimeProvider time)`; `Startup.cs`/`Program.cs`: add an optional `Func<IOrganizationSettingsService>? organizationSettingsFactory` seam and `if (organizationSettingsService is not null) { _ = builder.MapHandlers(() => new OrganizationSettingsHandlers(organizationSettingsService, registry)); }` next to the `OrgUnitHandlers` registration; `Program.cs` passes `IdentityComposition.CreateOrganizationSettingsService(new PostgresOrganizationStore(dataSource), TimeProvider.System)` (reuse the organization store instance `Program.cs` already creates if there is one). Touch nothing else in either file.
   8. Test doubles: `InMemoryIdentityStore.SetChatReceiptsEnabledAsync` replaces `ChatReceiptsEnabled` on the record, returns `NotFound` for an unknown organization, and when the value changed appends the audit entry through the same collection `IIdentityAuditWriter`/`IIdentityAuditReader` use (so `ListAuditLog` sees it). Compile-fix `CountingOrganizationStore` in `SessionResumeCharacterizationTests.cs` by forwarding.
3. **Client SDK** (`client/Nx.Socket`).
   1. `Abstractions/IOrganizationSettingsSocketClient.cs`: `Task<(OpStatus Status, bool ChatReceiptsEnabled)> GetOrganizationChatSettingsAsync(CancellationToken ct = default)` and `Task<OpStatus> SetChatReceiptsEnabledAsync(bool enabled, CancellationToken ct = default)`. Add it to the `ISocketSession` base list.
   2. `Session/SocketSession.OrganizationSettings.cs`: get uses `RequestAsync<GetOrganizationChatSettingsReply>(lease.Value, DefaultRequestTimeoutMs, ct)` and returns `(reply.Status, reply.Status == OpStatus.Ok && reply.ChatReceiptsEnabled)`; set uses `this.SendMutationAsync<SetChatReceiptsEnabled>(...)` with a `PopulateSetChatReceiptsEnabled` static helper with the same visibility as the sibling `Populate…` helpers, so it can be unit tested.
4. **Admin portal** (`wasm/`; follow `admin-portal` and `wasm/Nx.Web/README.md` "Adding a page").
   1. `AdminPermissions.SettingsManage = "organization.settings.manage"` with a summary. `AccessNodes` unchanged.
   2. `NavItem.For`: after the `units` entry add `if (can(AdminPermissions.SettingsManage)) items.Add(new NavItem("settings", "Nav_Settings"));`.
   3. `Screens/OrganizationSettingsScreen.cs`: ctor `(Func<IOrganizationSettingsSocketClient?> client, Func<string, bool> can)`; members `bool CanManage`, `bool ChatReceiptsEnabled` (last known server value, default `true`), `bool IsLoaded`, `bool IsLoading`, `bool IsBusy`, `string? LoadErrorKey`, `string? SaveErrorKey`, `bool HasOpenDialog => false`, `Task LoadAsync(CancellationToken)` (uses `LoadSequence`, maps failures with `ScreenErrors.ForStatus`/`ScreenErrors.Network` like `OrgUnitsScreen`), `Task<bool> SetChatReceiptsAsync(bool enabled, CancellationToken)` (no-op returning `true` when `enabled == ChatReceiptsEnabled`; ignores a second call while `IsBusy`; on `OpStatus.Ok` stores the value; on any other status or a transport exception keeps the old value and sets `SaveErrorKey`). It never throws for a transport failure and never persists anything.
   4. `Pages/Settings.razor` (`@page "/settings"`): `page-header` with `L["Settings_Title"]`, a `card` containing one `<input type="checkbox" id="settings-chat-receipts">` with its `<label>` and the hint text, the standard loading/error `state` blocks with a retry button, `@onchange` calling `SetChatReceiptsAsync`, success toast `Toast_SettingsSaved`, `Updates.SetBusyAsync("settings", _screen.IsBusy)`, reload on reconnect (copy `OnSessionChanged` from `Units.razor`), no inline style or script.
   5. `MainLayout.Redirect()`: add the same guard as `/audit`: `relative == "settings" && !Session.Can(AdminPermissions.SettingsManage)` navigates to `NavItem.For(Session.Can)[0].Href` with `replace: true`.
   6. `AuditText.KnownActions`: append `AuditAction.ChatReceiptsEnabled`, `AuditAction.ChatReceiptsDisabled`.
   7. Resx, both files, appended at the end in the same order (Vietnamese default): `Nav_Settings` (vi `Cài đặt tổ chức`, en `Organization settings`), `Settings_Title` (same texts), `Settings_ChatReceipts_Label` (vi `Hiển thị trạng thái đang nhập và đã xem`, en `Show typing indicators and read receipts`), `Settings_ChatReceipts_Hint` (vi `Áp dụng cho toàn bộ tổ chức: khi tắt, thành viên không còn thấy ai đang nhập hoặc ai đã xem tin nhắn. Tin chưa đọc của từng người vẫn được cập nhật bình thường.`, en `Applies to the whole organization. When off, members no longer see who is typing or who has seen a message. Each member's own unread counts keep working.`), `Toast_SettingsSaved` (vi `Đã lưu cài đặt`, en `Settings saved`), `Audit_Name_42` (vi `Đã bật trạng thái đang nhập và đã xem`, en `Typing and read receipts turned on`), `Audit_Name_43` (vi `Đã tắt trạng thái đang nhập và đã xem`, en `Typing and read receipts turned off`), `Audit_Sentence_42` (vi `đã bật hiển thị trạng thái đang nhập và đã xem cho tổ chức`, en `turned on typing indicators and read receipts for the organization`), `Audit_Sentence_43` (vi `đã tắt hiển thị trạng thái đang nhập và đã xem cho tổ chức`, en `turned off typing indicators and read receipts for the organization`). The audit sentences must not contain `{0}`: the row has no target.
   8. `layout.css`: one rule `.nav nav a[href="settings"] { --nav-icon: url(../img/nav-settings.svg); }` beside the others; `img/nav-settings.svg`: a simple monochrome icon in the style of the sibling `nav-*.svg` files (no script, no external reference).
   9. `e2e/smoke.mjs`: after the units/members steps add one step that opens `/settings`, reads the `#settings-chat-receipts` checkbox, toggles it, waits for the toast, reloads and expects the new value, then toggles it back. Keep the existing ids and `act-*` classes.
5. **Avalonia: remove the dead per-user toggle** (`ui/`). Delete exactly the items listed under D8 and nothing else.
   1. `UserPreferences.SendReadReceipts`, `WorkspacePreferences.SendReadReceipts` and its mapping line in `From`, and fix the summary "eight workspace flags" to the real count.
   2. `SettingsViewModel`: the `SendReadReceipts` observable property, its line in the preferences snapshot (`~:660`) and in the apply method (`~:712`), and `OnSendReadReceiptsChanged` in `SettingsViewModel.ChangeHandlers.cs`.
   3. `SettingsModalView.axaml`: the whole `Grid` that binds `SendReadReceipts` and the one `Border Height="1"` separator next to it, so the privacy card still has exactly one separator between rows.
   4. `WorkspaceViewModel.MarkRoomReadIfNeededAsync`: replace `if (_prefs.SendReadReceipts) { await _session.MarkReadAsync(...); }` by the bare `await _session.MarkReadAsync(room.RoomId, room.LastSeq, ct).ConfigureAwait(true);`. Do not touch anything else in the file; its line count must drop by 3 and no architecture number changes.
   5. Delete the `SettingsReadReceiptsLabel` entry from both resx files and the property from `LocalizationService.Strings.cs`. All other keys stay in place; no other key is removed or renamed.
   6. Update `SettingsViewModelTests` (remove the `SendReadReceipts = false` block and its two `readsBefore` assertions; keep the typing assertions) and `WorkspacePreferencesTests` (remove the read-receipt assertions and initializer). Add `ReadReceiptsPreferenceRemovedTests` (Tests section).
6. **Docs** (`.agents/skills`). `admin-portal/SKILL.md`: add a `/settings` row to the "Screens and permission nodes" table (shown with `organization.settings.manage`, one switch, `GetOrganizationChatSettings`/`SetChatReceiptsEnabled`, audited `Audit_Name_42/43`), and add `organization.settings.manage` to the sentence that lists the permission nodes the portal copies. `chat-domain/SKILL.md`: extend the "Read receipts (prompt 170)" bullet with "Administrators change the switch from the portal `/settings` page (`SetChatReceiptsEnabled` `0x1052`, audited)". Touch nothing else.

## Tests (names are binding)

Contracts (`tests/contracts/Nx.Contracts.Tests/OrganizationChatSettingsContractTests.cs`):
- `GetOrganizationChatSettings_OpCode_Is0x1050`
- `GetOrganizationChatSettingsReply_OpCode_Is0x1051`
- `SetChatReceiptsEnabled_OpCode_Is0x1052`
- `SetChatReceiptsEnabled_RoundTrips_Enabled` (both `true` and `false`)
- `GetOrganizationChatSettingsReply_RoundTrips_StatusAndFlag`
- `AuditAction_ChatReceipts_Values_Are42And43`
- the existing golden-manifest tests pass with the regenerated manifests.

Server unit (`tests/server/Nx.Application.Tests/OrganizationSettingsServiceTests.cs`, `InMemoryIdentityStore`):
- `Set_WithoutSettingsManage_ReturnsForbidden_AndWritesNothing_AndNoAudit` (a context holding `organization.member.update` and `organization.role.manage` but not the node)
- `Get_WithoutSettingsManage_ReturnsForbidden`
- `Set_EmptyOrganizationOrMember_ReturnsUnauthorized`
- `Set_False_StoresFalse_AndWritesOneChatReceiptsDisabledAuditRowWithActorId`
- `Set_True_AfterFalse_WritesOneChatReceiptsEnabledAuditRow`
- `Set_SameValueTwice_IsOkBothTimes_AndWritesNoSecondAuditRow`
- `Set_UnknownOrganization_ReturnsNotFound`
- `Get_ReturnsStoredValue_DefaultTrueForNewOrganization`
- `Set_ChangesOnlyTheCallersOrganization` (two organizations; the other keeps its value)
- `AuditRow_HasNoTargetNoDetail_OnlyActorAndAction`

Server integration (PostgreSQL via Testcontainers, `[Trait("Category","Integration")]`, `OrganizationSettingsStoreIntegrationTests.cs`):
- `SetChatReceiptsEnabled_UpdatesColumn_AndInsertsAuditRowInOneTransaction`
- `SetChatReceiptsEnabled_SameValue_ChangesNothingAndInsertsNoAuditRow`
- `SetChatReceiptsEnabled_OtherOrganizationSession_LeavesFirstOrganizationUntouched`
- `SetChatReceiptsEnabled_UnknownOrganization_ReturnsNotFound`
- `SetChatReceiptsEnabled_AuditInsertFails_RollsBackTheUpdate` (force the failure with a malformed actor foreign key or a closed connection, whichever the neighbouring `OrgUnitStoreIntegrationTests` already uses)
- the schema and tenant guards `SqlTenantIsolationGuardTests` and `SqlPrepareSmokeIntegrationTests` pass with the two new constants.

Server wire (`tests/server/Nx.Host.Tests/OrganizationSettingsWebSocketIntegrationTests.cs`, in-process Nalix, neighbouring `OrgUnitWebSocketIntegrationTests` and `ChatPresenceWebSocketIntegrationTests` fixtures):
- `SetThenGet_OverWebSocket_ReturnsOkAndTheNewValue`
- `SetChatReceiptsEnabled_UnauthenticatedSession_IsRejected`
- `BothPackets_WithoutSettingsManage_AreForbidden_AndWriteNoAudit`
- `SystemRoles_OwnerAndAdminHoldSettingsManage_OthersDoNot` (all eight system roles)
- `SetChatReceiptsEnabledFalse_ThenTyping_PublishesNoTypingEvent_AndGetRoomReadStatesReportsReceiptsDisabled` (the end-to-end proof of D6: admin turns it off, the other member's `SetTyping` reaches nobody and `GetRoomReadStates` returns `ReceiptsEnabled == false`; then turn it on and both work again)
- `AuditLog_ListsTheChange_WithActionAndActor` (`ListAuditLog` returns the `ChatReceiptsDisabled` row to a caller holding `compliance.audit.read`)

Client SDK (`tests/client/Nx.Socket.Tests/SocketSessionOrganizationSettingsTests.cs`):
- `SetChatReceiptsEnabled_Populate_RoundTripsEnabled`
- `GetOrganizationChatSettings_ErrorStatus_ReturnsFalseFlag`

Portal (`tests/wasm/Nx.Web.Tests/OrganizationSettingsScreenTests.cs`, NSubstitute client):
- `Load_Ok_SetsFlagAndIsLoaded`
- `Load_Forbidden_SetsForbiddenErrorKey_AndKeepsDefault`
- `Load_TransportFailure_SetsNetworkErrorKey`
- `Set_Ok_StoresNewValue_AndCallsClientOnce`
- `Set_SameValue_DoesNotCallTheClient`
- `Set_ServerRejects_KeepsOldValue_AndSetsSaveErrorKey`
- `Set_TransportFailure_KeepsOldValue_AndSetsNetworkSaveErrorKey`
- `Set_WhileBusy_IgnoresSecondCall`
- `CanManage_FollowsSettingsManageNode`
- `NavItem_SettingsShownOnlyWithSettingsManage` (also asserts the order `units`, `settings`, `channels`)
- `AuditText_KnownActions_IncludeBothChatReceiptsActions`
- `Resx_AuditKeys42And43_ExistInBothCultures_WithoutTargetPlaceholder` (neighbouring parity tests already cover key parity; this one asserts the sentences contain no `{0}`)

Avalonia (`tests/app/Nx.UI.Tests/ReadReceiptsPreferenceRemovedTests.cs`):
- `UserPreferences_HasNoSendReadReceiptsProperty`
- `WorkspacePreferences_HasNoSendReadReceiptsProperty`
- `SettingsView_HasNoReadReceiptsRow_AndNoDanglingSeparator` (file-based like `OmnichannelSupportStatusRemovedTests.DetailsView_HasNoSupportStatusSection`; counts that the privacy card has one `Border Height="1"` fewer than before)
- `ResxKey_SettingsReadReceiptsLabel_IsGoneInBothCultures`
- `LegacyPreferencesJsonWithSendReadReceipts_StillDeserializes` (a stored `UserPreferences` JSON that still contains `"SendReadReceipts": false` loads with every other value intact)
- `SelectRoom_WithUnread_AlwaysSendsMarkRead` (uses the harness of `TimelinePushOrderingTests` that already asserts `Session.Received(1).MarkReadAsync(room, seq, ...)`; no preference can suppress it)
- the existing `SettingsViewModelTests` flow passes with the read-receipt block removed and the typing assertions kept; `LocalizationResxTests` pass.

Architecture (existing, must stay green with no edit): `IdentityAndPushBoundaryTests`, `WorkspaceViewModelStructureTests`, `LayerDependencyTests`, `ChatPersistenceStructureTests`.

## Constraints

- **Architecture budgets (`avalonia-client`, `review-gates`).** No file under `tests/architecture/**` is edited. `WorkspaceViewModel.cs` only loses lines. No new `SocketWorkspaceSession*.cs` or `WorkspaceViewModel*.cs`. The plausible wrong fixes are adding a `WorkspaceViewModel.Privacy.cs` partial or raising a cap to make room for anything: neither is needed because this prompt adds no Avalonia code.
- **Org isolation and tenancy (`identity-and-deployment`, `do-not-do`).** The organization id comes only from `RequestContext`; neither packet has an organization field. The update runs in an `OrganizationDbSession` so the audit row is under forced RLS, and the cross-org store and service tests are mandatory. The plausible wrong fix is an `UPDATE organization ... WHERE slug = $1` taking the slug from the packet: wrong, an admin could name another tenant.
- **Permission (`identity-and-deployment`).** Use `organization.settings.manage` only. Do not widen `organization.member.update`, do not add a node, do not add it to `AdminPermissions.AccessNodes`, do not change `SystemRoleCatalog` (Owner and Admin already hold it through `*` and `organization.*`).
- **Audit and privacy (`chat-domain`, PDP Law 91/2025).** The audit row holds the actor member id, the action and the timestamp, no detail, no message text, no name. No new `[LoggerMessage]` and no new log line carrying member ids. The switch is a privacy control: the default stays `true` (unchanged from 170) and nothing in this prompt flips it for existing organizations.
- **Plausible wrong fix: touching 170's rules.** `RoomPresenceService`, `RoomMessagingService`, `ChatReceiptPolicy` and the realtime notifier have no diff. The server already honours the switch on every call; this prompt only makes it editable.
- **Plausible wrong fix: a push or a client cache.** Do not add an `OrganizationChatSettingsChangedEvent`, a `RoomListChangeKind` value, a polling timer or a client-side copy of the switch (D6). The Avalonia client keeps using `GetRoomReadStatesReply.ReceiptsEnabled`.
- **Plausible wrong fix: hiding the per-user toggle instead of removing it.** A property nobody can set and nothing reads is dead code. Also wrong: keeping `SendReadReceipts` and gating only the receipt, because the server cannot tell a cursor advance from a receipt (one `last_read_seq`), and splitting them is a new protocol.
- **Wire (`nalix-core`).** Three opcodes only, each with a handler in this prompt (`feedback_no_speculative_contracts`); the set replies `MutationResult` through `PacketReplies.ExecuteAuthenticatedMutationAsync`; update both golden manifests in the same PR; `WireProtocol.Version` stays `1` (`git diff origin/master -- contracts/Nx.Contracts.Common` empty). Standard Nalix attributes only.
- **Portal (`admin-portal`).** Administration only: no chat or message screen. No `HttpClient`, no new HTTP endpoint, no storage or logging of anything new, no inline script or style, CSP and `_headers` untouched. `wasm/` must not reference `ui/`, `app/` or `server/`. Resx keys are append-only and both files keep the same order; every visible string, `aria-label` and `title` is a key. Names carry no `Nx`, `Admin` or `Core` prefix or suffix (`feedback_project_naming`).
- **Resx deletion in `ui/` is the one exception to append-only,** limited to `SettingsReadReceiptsLabel`, with the `OmnichannelSupportStatusRemovedTests` precedent. Do not reorder or reformat other entries; keep the diff to the one entry per file.
- **C# 14 / Native AOT (`csharp-aot`).** PPN Systems Apache-2.0 two-line header, explicit types (no `var`), `this.` on instance members (match the local file where it uses `_field`), source generators only, no reflection serializers, no EF Core, no `System.Security.Cryptography` in `server/`, hand-written SQL with hand-written readers, line length at most 150.
- **Testing (`testing`).** Testcontainers for the store tests, in-process Nalix for the wire tests, NSubstitute for portal screens; follow the neighbouring fixtures.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `SetChatReceiptsEnabled` (`0x1052`) with `Enabled = false`, sent by a session holding `organization.settings.manage`, returns `MutationResult` with `OpStatus.Ok`; `organization.chat_receipts_enabled` becomes `false` for exactly the caller's organization, and exactly one `audit_log` row exists with `action = 43`, `actor_member_id` = the caller, `target_kind = 0`, `detail_json IS NULL` (`Set_False_StoresFalse_AndWritesOneChatReceiptsDisabledAuditRowWithActorId`, `SetChatReceiptsEnabled_UpdatesColumn_AndInsertsAuditRowInOneTransaction`).
- [ ] The same packet with `Enabled = true` afterwards writes one row with `action = 42`; repeating the current value returns `Ok` and writes no row (`Set_SameValueTwice_IsOkBothTimes_AndWritesNoSecondAuditRow`, `SetChatReceiptsEnabled_SameValue_ChangesNothingAndInsertsNoAuditRow`).
- [ ] `GetOrganizationChatSettings` (`0x1050`) returns `GetOrganizationChatSettingsReply` (`0x1051`) with `Status = Ok` and the stored flag (`true` for an organization that never changed it); both packets return `OpStatus.Forbidden` for a session without `organization.settings.manage` (including one that holds `organization.member.update` and `organization.role.manage`) and write nothing; an unauthenticated session is rejected (`BothPackets_WithoutSettingsManage_AreForbidden_AndWriteNoAudit`, `SetChatReceiptsEnabled_UnauthenticatedSession_IsRejected`).
- [ ] Org isolation: a session bound to organization B sending `SetChatReceiptsEnabled` changes only B's row and leaves A's `chat_receipts_enabled` and A's audit rows unchanged; neither packet has an organization field (`SetChatReceiptsEnabled_OtherOrganizationSession_LeavesFirstOrganizationUntouched`, `Set_ChangesOnlyTheCallersOrganization`).
- [ ] The update and the audit row commit or roll back together (`SetChatReceiptsEnabled_AuditInsertFails_RollsBackTheUpdate`).
- [ ] End to end (D6): after an admin sets `false`, a member's `SetTyping` produces no `RoomTypingEvent` for the other member and `GetRoomReadStates` returns `ReceiptsEnabled == false` with empty arrays; after `true` both work again; no code under `RoomPresenceService`/`RoomMessagingService` changed (`SetChatReceiptsEnabledFalse_ThenTyping_PublishesNoTypingEvent_AndGetRoomReadStatesReportsReceiptsDisabled`, `git diff origin/master --stat` shows no file under `server/Nx.Application/Chat`).
- [ ] The audit log shows the change: `ListAuditLog` returns the `ChatReceiptsDisabled` row (`AuditLog_ListsTheChange_WithActionAndActor`), and the portal audit screen renders `Audit_Sentence_42/43` without a target placeholder (`Resx_AuditKeys42And43_ExistInBothCultures_WithoutTargetPlaceholder`).
- [ ] Portal: `/settings` appears in the navigation only for a member holding `organization.settings.manage` and is redirected away from otherwise; the page loads the flag, saves on change with one request in flight, keeps the old value and shows an error on failure; the page makes no HTTP request and stores nothing in the browser (`OrganizationSettingsScreenTests`, `NavItem_SettingsShownOnlyWithSettingsManage`, `node wasm/Nx.Web/e2e/smoke.mjs` prints `SMOKE PASSED`).
- [ ] Both golden manifests contain `0x1050`, `0x1051`, `0x1052` and the `AuditAction` line ends with `ChatReceiptsEnabled=42 | ChatReceiptsDisabled=43`; the golden tests pass; `WireProtocol.Version` is unchanged.
- [ ] `git diff origin/master --stat` shows no migration, no change to `contracts/Nx.Contracts.Common`, `contracts/Nx.Contracts.Chat`, `Permissions.cs`, `SystemRoleCatalog.cs`, `NotificationPolicy.cs`, `RoomPresenceService.cs`, `RoomMessagingService.cs`, `RoomPresenceViewModel.cs`, anything under `satellites/` or `tests/architecture/`, and no change to `wwwroot/_headers`.
- [ ] `IdentityAndPushBoundaryTests` passes: `IOrganizationStore` declares 5 methods (at most 9), `PostgresOrganizationStore` implements one port, and `server/Nx.Application/Identity` plus `server/Nx.Handlers/Identity` contain no Push reference.
- [ ] Avalonia: `UserPreferences` and `WorkspacePreferences` have no `SendReadReceipts`; the settings privacy card shows `ShowOnlineStatus`, typing indicator and the stranger-message row with no extra separator; `SettingsReadReceiptsLabel` is gone from both resx files and `LocalizationService`; `SendTypingIndicator` still works (`ReadReceiptsPreferenceRemovedTests`, `SettingsViewModelTests`).
- [ ] Selecting a room with unread messages now always sends `MarkRoomRead` (`SelectRoom_WithUnread_AlwaysSendsMarkRead`), and a legacy stored preferences JSON containing `SendReadReceipts` still loads (`LegacyPreferencesJsonWithSendReadReceipts_StillDeserializes`).
- [ ] `WorkspaceViewModel.cs` has 3 fewer lines than on `origin/master` and no number in `tests/architecture/**` changed.
- [ ] The PR description records D1–D10 with the alternatives not built, the premise correction in D8 (the toggle was wired and disabled the read cursor), the opcode and `AuditAction` re-check against all `origin/*` branches, whether 165 had merged (manifest merge), and the follow-ups: a live refresh of an already-open room when the switch changes (D6), an organization-settings page for further switches (each its own per-verb packet), and a member-facing indicator that the organization has turned receipts off.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)` and zero test failures.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Identity/Nx.Contracts.Identity.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build ui/Nx.UI.Showcase/Nx.UI.Showcase.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# AOT gate for the host (server must stay trimming/AOT clean):
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64 -p:PublishAot=true
# Portal browser proof against a real Nx.Host and PostgreSQL (admin-portal skill; restore the stamped index.html/version.json afterwards):
node wasm/Nx.Web/e2e/smoke.mjs
# Gates (all must print nothing):
#   git grep -n "SendReadReceipts\|SettingsReadReceiptsLabel" -- ui app client server tests/app
#   git diff origin/master --stat -- tests/architecture satellites contracts/Nx.Contracts.Chat contracts/Nx.Contracts.Common server/Nx.Infrastructure/Migrations
```

## Out of scope

- Any change to how 170 applies the switch (`RoomPresenceService`, `RoomMessagingService`, `ChatReceiptPolicy`, the thresholds 20 and 50), per-room or per-member overrides, and any per-member opt-out of receipts.
- A push event, polling or client cache for live propagation of the switch (D6), and making an already-open room refresh its "Seen by" line.
- Any other organization setting (name, retention, default notification level, the stranger-DM policy), an Avalonia screen for the switch, and showing the switch state to non-admin members.
- Changing `SendTypingIndicator` or any other per-user preference.
- A migration, a new permission node, a change to system roles, a new `AuditTargetKind`, `WireProtocol.Version`, `Startup.cs`/`Program.cs` beyond the factory seam and registration, `Directory.Packages.props`, `Nx.sln`, the CSP and `_headers`, and any number in `tests/architecture/**`.
