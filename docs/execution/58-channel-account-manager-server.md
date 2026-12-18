# 58 — Channel account manager: one appointed employee re-assigns an account's conversations (server, contracts, socket client)

> **Type:** feat
> **Scope:** `contracts/omnichannel` + `contracts/identity` (audit enum), `server/omnichannel` accounts + workflow, `server/infrastructure` migration `0012`, `client/Nx.Socket` (shared: wire manifest, one migration, `OmnichannelComposition.cs`)
> **Depends on:** 51, 52, 54, 57 (all merged; this prompt was written against `origin/master` `a27fdfd93beb`). **Runs before 61** (portal and app UI). Parallel-safe with 60 (routing split) and ordered before 59 (deferred session opens): see "Sequencing".
> **Branch:** `feat/58-channel-account-manager-server`
> **Migration:** `0012_omni_channel_account_manager.sql` (`0011_omni_outbound_claim_lease.sql` is the last on `origin/master`; re-check with `git ls-tree --name-only origin/master server/Nx.Infrastructure/Migrations/Scripts/` before writing it, and take the next free number if 0012 is gone).
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/OmnichannelOpCode.cs`
> - `contracts/Nx.Contracts.Omnichannel/C2S/SetChannelAccountManager.cs` (new)
> - `contracts/Nx.Contracts.Omnichannel/Accounts/ChannelAccountWire.cs`
> - `contracts/Nx.Contracts.Identity/AuditAction.cs`
> - `contracts/Nx.Contracts.Identity/AuditTargetKind.cs`
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/ChannelAccountManagerContractTests.cs` (new)
> - `server/Nx.Domain/Omnichannel/ChannelAccountRecord.cs`
> - `server/Nx.Domain/Omnichannel/ChannelAccountManagerChange.cs` (new)
> - `server/Nx.Abstractions/Omnichannel/IChannelAccountManagerService.cs` (new)
> - `server/Nx.Abstractions/Omnichannel/IOmnichannelService.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IChannelAccountStore.cs`
> - `server/Nx.Application/Omnichannel/Accounts/ChannelAccountManagerService.cs` (new)
> - `server/Nx.Application/Omnichannel/Conversations/ConversationWorkflowService.cs`
> - `server/Nx.Application/Omnichannel/OmnichannelService.cs`
> - `server/Nx.Application/Omnichannel/OmnichannelLogging.cs`
> - `server/Nx.Infrastructure/Migrations/Scripts/0012_omni_channel_account_manager.sql` (new)
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelDataReaderMapper.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresChannelAccountStore.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs`
> - `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
> - `server/Nx.Host/Composition/OmnichannelComposition.cs`
> - `client/Nx.Socket/Abstractions/IOmnichannelSocketClient.cs`
> - `client/Nx.Socket/Omnichannel/ChannelAccountSnapshot.cs`
> - `client/Nx.Socket/Session/SocketSession.ChannelAccounts.cs`
> - `client/Nx.Socket/Session/SocketSession.Omnichannel.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/server/Nx.Application.Tests/ChannelAccountManagerServiceTests.cs` (new)
> - `tests/server/Nx.Application.Tests/ChannelAccountManagerStoreIntegrationTests.cs` (new)
> - `tests/server/Nx.Application.Tests/OmnichannelServiceComposer.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelServiceTests.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs`
> - `tests/client/Nx.Socket.Tests/SocketSessionChannelAccountManagerTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelApplicationStructureTests.cs`
> - `.agents/skills/omnichannel/reference/routing-and-inbox.md`
> - `docs/execution/58-channel-account-manager-server.md`

## Context

Owner decisions (2026-12-18, not open for change here): there is **no** per-account visibility restriction, so whoever holds an omnichannel permission keeps seeing every account's conversations. An administrator may appoint **one employee as the manager of one channel account** (a Zalo account in practice); that employee then **re-assigns that account's conversations to agents** ("admin gán cho 1 nhân viên quản lý zalo đó, rồi nhân viên đó đi phân lại"). Supervisor keeps `omnichannel.channel_account.manage`. The web portal is where the appointment is made (prompt 61); the Avalonia app keeps assigning as it does today.

Today only holders of `omnichannel.conversation.assign` can call `SetConversationAssignees` (`0x4018`). This prompt adds the smallest server rule that lets the appointed manager do that, and only that, for the one account: a nullable `manager_member_id` per channel account, a command to set or clear it, an audit trail, automatic clearing when the member is disabled, and the wire/socket plumbing the portal and app need. `AGENTS.md` locks per-organization isolation (`organization_id` in every table and query, fail-closed), no cross-org references, wire packets only together with their handler and tests, and the 2-tier RBAC model (the appointment never grants a permission node; it is a per-account exception checked in the service).

## Findings

All facts verified at `origin/master` `a27fdfd93beb` (`perf(infra): adopt OpenDeferredAsync in Chat, Identity and Push stores [exec/54] (#92)`). Layout on master differs from older prompts and from `AGENTS.md`: clients are `client/Nx.Socket`, `client/Nx.Client.Sessions`; the portal is `wasm/Nx.Web*`; the showcase is `ui/Nx.UI.Showcase`; tests are under `tests/{client,wasm,satellites,...}`. Server `Omni*` types lost the prefix (`ChannelAccountService`, `ConversationWorkflowService`, `RoutingService`).

**How accounts are stored**

- Verified: table `omni_channel_account (organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason, session_material_encrypted, proxy_url, created_by_member_id, created_at, updated_at, last_connected_at)`, PK `(organization_id, id)`, unique `(organization_id, channel_kind, external_account_uid)` — `server/Nx.Infrastructure/Migrations/Scripts/0002_omnichannel.sql:27-46`. Forced RLS with policy `nx_omni_channel_account_org_isolation` — `0002_omnichannel.sql:294-299`. No foreign key to `member` (`created_by_member_id` has none).
- Verified: statements live in `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`; `AccountColumns` (`:12-15`) is shared by `UpsertChannelAccount` (`:58-68`), `FindChannelAccountByExternalUid` (`:70-74`), `GetChannelAccount` (`:76-80`), `ListChannelAccounts` (`:82-87`). `UpsertChannelAccount`'s `ON CONFLICT … DO UPDATE` sets only `display_name`, `proxy_url`, `updated_at` — it never touches other columns, so a re-login keeps a manager. `SaveSessionMaterial` (`:98-105`) and `SetChannelAccountState` (`:89-96`) also leave unknown columns alone.
- Verified: the row is mapped positionally by `OmnichannelDataReaderMapper.ReadAccountAsync` (`server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelDataReaderMapper.cs:20-37`, ordinals 0-11); the domain record is `server/Nx.Domain/Omnichannel/ChannelAccountRecord.cs:11-48`.
- Verified: the port `IChannelAccountStore` has **7** methods (`server/Nx.Abstractions/Persistence/Omnichannel/IChannelAccountStore.cs:18-51`); the architecture test allows at most **8** per omnichannel port — `tests/architecture/Nx.Architecture.Tests/OmnichannelPersistenceStructureTests.cs:81` (`methods > 8`). One new method fits; a second would not.
- Verified: a trigger `trg_omni_channel_account_notify` fires `AFTER UPDATE OF state, state_reason, display_name` and sends `pg_notify('nx_omni_account', org:id)` (ids only) — `0004_omnichannel_realtime.sql:33-44`; the Host relays it with `GetChannelAccountAsync` + `PublishChannelAccountStatusChangedAsync` — `server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs:189-196`.
- Verified: `MemberStatus` is `Invited = 1, Active = 2, Disabled = 3` — `contracts/Nx.Contracts.Identity/MemberStatus.cs:9-18`. Disabling runs in one tenant transaction (`SetStatusAsync`, session revoke, audit insert) — `server/Nx.Infrastructure/Persistence/Identity/PostgresMemberAdministrationStore.cs:32-71`; nothing in it touches omnichannel tables.

**How permissions and assignment work today**

- Verified: `CallerAccessGuard.GateAsync` requires an **active** caller (`OrganizationMemberValidator.GetActiveCallerAsync`, `Status == Active`) and then the permission node — `server/Nx.Application/Omnichannel/CallerAccessGuard.cs:64-75`; `HasAssign` is the static `omnichannel.conversation.assign` check — `:44-45`; visibility is bypassed only for assign holders — `:78-106`.
- Verified: `ConversationWorkflowService.SetAssigneesAsync` gates on `OmnichannelConversationAssign` (`server/Nx.Application/Omnichannel/Conversations/ConversationWorkflowService.cs:58`), validates the assignees as active same-organization members with `rejectInactiveTargets = true` and maps `Forbidden` to `Invalid` (`:75-81`), caps at 20 (`:64-67`), writes with `SetConversationAssigneesAsync` and publishes `ConversationChanged` (`:89-98`). `SetStateAsync` allows assign holders or an assignee who also holds `conversation.handle` (`:127-133`).
- Verified: the handler for `SetConversationAssignees` (`0x4018`) is `[RequirePermission(Permissions.OmnichannelConversationAssign)]` — `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs:332-349`; a denied attribute answers the common `MutationResult` with `Forbidden` before the service runs. `SetConversationState` already uses `[RequirePermission(OmnichannelConversationRead)]` plus the service rule — `:351-368` — the pattern to copy.
- Verified: an agent without assign (role `omni-agent`: `organization.member.read`, `conversation.read`, `conversation.handle`, `note.write` — `server/Nx.Domain/Identity/SystemRoleCatalog.cs:124-140`) can read visible conversations, write notes, reply **only as an assignee** (or, with routing `SelfClaim` + `AutoAssignFirstReplier`, as the first replier of an unassigned conversation — `OutboundMessageService.cs:128-136`), and self-claim an **unassigned** conversation with `TakeConversation` (`0x4028`, `RoutingService.cs:283-341`; an already-assigned conversation needs assign, `:315-320`). It cannot assign or re-assign.
- Verified: `omnichannel.channel_account.manage` gates `StartZaloQrLogin`, `CancelZaloQrLogin`, `DisconnectChannelAccount`, `ReconnectChannelAccount` (`ChannelAccountService.cs:61,102,175`; handlers `OmnichannelHandlers.cs:46,82,138,156`) and the routing settings handlers. `ListChannelAccounts` (`0x4004`) needs only `conversation.read`; for callers without `manage` the service clears `StateReason` and `LastConnectedAt` and returns `CallerCanManage` — `ChannelAccountService.cs:134-159`, handler `OmnichannelHandlers.cs:94-130`.
- Verified: realtime group `omni-acct-mgr:{org}` (`RealtimePublisher.cs:781-783`) holds connections with `conversation.read` **and** `channel_account.manage` — joined at sign-in (`:77-92`) and re-evaluated on permission change (`:336-354`). `PublishChannelAccountStatusChangedAsync` sends a redacted event (`account with { StateReason = "", LastConnectedAt = null }`) to the reader group and the full account to `omni-acct-mgr` — `:463-500`. `record with {…}` keeps every other field, so a new `ManagerMemberId` reaches readers.
- Verified: the app builds "needs login" notices only when `CallerCanManage` is true — `app/Nx.Shell/Services/SocketWorkspaceSession.Omnichannel.cs:498-512` — and the portal Channels page needs `omnichannel.channel_account.manage` — `wasm/Nx.Web.ViewModels/Screens/ChannelAccountsScreen.cs:77,141`.
- Verified: visibility modes (`All` default, `AssignedAndUnassigned`, `AssignedOnly`) are per account in routing settings and apply to callers without assign — `server/Nx.Domain/Omnichannel/Routing/RoutingRecords.cs:29`, `VisibilityPolicy.cs:17-34`, `0005_omnichannel_routing.sql:11,19`.

**Audit coverage**

- Verified: audit rows are written inside the tenant transaction by identity stores through `AuditLogWriter.InsertAuditLogAsync(OrganizationDbSession, …)` (`internal static`, `server/Nx.Infrastructure/Persistence/Identity/AuditLogWriter.cs:17-35`); `AuditAction` stops at `PasswordResetByAdmin = 16` (`contracts/Nx.Contracts.Identity/AuditAction.cs:51`); `AuditTargetKind` is `None, Member, DeviceSession, Role` (`AuditTargetKind.cs:7-19`). **No channel account, Zalo login, disconnect or routing change is audited today.** The audit list resolves the target name from `target_member_id` — `server/Nx.Infrastructure/Persistence/Identity/IdentitySql.cs:384-400`. The portal renders unknown actions with `Audit_Sentence_Unknown` (`wasm/Nx.Web.ViewModels/Screens/AuditText.cs:32-33`) and no test enumerates the enum, so appending values is safe before prompt 61 adds sentences.
- Verified: the member picker data source `ListOrganizationMembers` (`0x1018`) needs `organization.member.read`, which `omni-agent` holds, and returns **active** members only, at most 200 — `IdentityHandlers.cs:430-437`, `MemberAccountService.cs:234-251`.

**Structure rules this prompt must respect**

- Verified: `IChannelAccountService` already has the maximum **5** methods, `OmnichannelService.cs` is 126 lines (max 150), and the composite `IOmnichannelService` must declare exactly the sum of its collaborators' methods — `tests/architecture/Nx.Architecture.Tests/OmnichannelApplicationStructureTests.cs:22-40,43-58,60-94`. So the new command **cannot** be added to `IChannelAccountService`; it gets its own collaborator interface and the architecture test lists are extended (extending, not loosening any limit).
- Verified: wire manifest lines list only top-level packets (`BuildManifest`, `tests/contracts/Nx.Contracts.Tests/WireManifestGoldenTests.cs:32-62`); fields of the nested `ChannelAccountWire` are not in it. Current neighbours: `0x4006` line 95, `0x4008` line 96 of `wire-manifest.v1.txt`.
- Verified: `WireProtocol.Version = 1` — `contracts/Nx.Contracts.Common/WireProtocol.cs:15`. `review-gates` classes a new packet and an appended field as additive (no bump); prompts 14, 17 and 32 appended fields the same way and `ChannelAccountHealthContractTests` already guards `Version == 1`.
- Verified: migrations are embedded by `server/Nx.Infrastructure/Nx.Infrastructure.csproj:22` (`Migrations\Scripts\*.sql`) and listed by name in `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs:26` (const) and `:95` (`Assert.Equal([BaselineResourceName, … OmnichannelClaimLeaseResourceName], sqlResources)`).
- Verified: `new ConversationWorkflowService(…)` appears only in `OmnichannelComposition.cs:64` and `tests/server/Nx.Application.Tests/OmnichannelServiceComposer.cs`; `new OmnichannelService(…)` in `OmnichannelComposition.cs:84` and the same composer (`:37`).
- Suspected: `Nx.Infrastructure` cannot reference `Nx.Application` (so the store cannot use `Nx.Application.Identity.AuditDetail`). Check: read `server/Nx.Infrastructure/Nx.Infrastructure.csproj` project references. The design below does not depend on the answer (the store builds a tiny JSON string from a `Guid` itself).
- Suspected: the Host WebSocket fixture can sign in members of two organizations. Check: read the fixture at the top of `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs`. If it cannot, the cross-organization case is covered by the store test only and the PR says so.

## Design (fixed — do not redesign)

**D1. Data.** `omni_channel_account.manager_member_id uuid NULL`, with a composite foreign key `(organization_id, manager_member_id) → member (organization_id, id)` (a manager of another organization is impossible at the database level; a `NULL` manager is allowed by the default `MATCH SIMPLE`). The appointment applies to any account kind (Zalo or Messenger); the owner's wording is about Zalo but a kind check adds a rule with no benefit.

**D2. Appointment command.** New packet `SetChannelAccountManager` (`0x400A`, replies the common `MutationResult`): `ChannelAccountId` (Guid), `ManagerMemberId` (Guid; `Guid.Empty` clears). Permission: `omnichannel.channel_account.manage` (handler attribute **and** service gate). Rules, in order: gate (inactive caller `Unauthorized`, missing node `Forbidden`) → `ChannelAccountId == Guid.Empty` `Invalid` → account not in the caller's organization `NotFound` → non-empty manager: not a member of the caller's organization `NotFound`, member not `Active` (including `Invited` and `Disabled`) `Invalid` → store write. Setting the same manager again is `Ok` and writes nothing (no audit row, no event). One manager per account; replacing is one call.

**D3. The manager's right.** `SetAssigneesAsync` accepts the caller when they hold `omnichannel.conversation.assign` **or** all of: caller is an active member holding `omnichannel.conversation.read`, the conversation exists in the caller's organization, and `omni_channel_account.manager_member_id` of the conversation's `channel_account_id` equals the caller. Everything else about `SetAssigneesAsync` is unchanged (assignees must be active members of the organization, at most 20, `ConversationChanged` published). The handler attribute for `0x4018` is relaxed to `conversation.read` (like `SetConversationState`) and **the service is the gate**. A caller who is neither an assign holder nor the manager gets `Forbidden` whether the conversation exists or not (no existence leak). The manager does **not** gain: `conversation.assign` (so `SetState`, tags, `TakeConversation` replacement, `SetAgentAvailability`, quick-reply and tag catalog management are untouched), visibility changes (a restricted visibility mode still hides conversations from list and sync results; the default is `All`), re-login, reconnect, disconnect, routing settings, the state reason, or the `omni-acct-mgr` group.

**D4. Least-privilege answer on re-login and health (flagged, see "Owner decisions needed").** The appointed manager is **not** a "manager" in the sense of `omnichannel.channel_account.manage`: no re-login, no reconnect, no state reason, no re-login notice. The server rule in D3 is the only thing the appointment unlocks. Admins and supervisors (holders of `manage`) keep receiving the re-login notices from prompt 32 unchanged.

**D5. Disabled member.** The member-disable transaction is the only path that changes a member to `Disabled = 3`. A database trigger `trg_member_disabled_clear_account_manager` (`AFTER UPDATE OF status ON member … WHEN (NEW.status = 3 AND OLD.status IS DISTINCT FROM 3)`) clears `manager_member_id` of that organization's accounts in the same transaction. Justification: atomic with the disable, covers every present and future disable path without editing the identity stores, scoped by `organization_id = NEW.organization_id`. Re-enabling does **not** restore the appointment (offboarding must not silently restore authority; an admin appoints again). Independently of the trigger the rule fails closed: a disabled caller already fails `GateAsync` (`Status == Active`), so a stale value could never grant anything. The clear is **not** a separate audit row (the `MemberDisabled` row already exists); the trigger touches `updated_at` and so fires the existing account NOTIFY, which refreshes clients.

**D6. Live refresh and wire.** The NOTIFY trigger is recreated to also fire on `manager_member_id`, so the existing `ChannelAccountStatusChangedEvent` (`0x4801`) carries the change to every reader and manager without a new event. One field is appended to `ChannelAccountWire`: `[SerializeOrder(6)] Guid ManagerMemberId` (`Guid.Empty` = none). It is **not** redacted: the id of an employee managing an account is not sensitive and every reader needs it (the app decides locally whether the caller manages a room's account; the portal shows the name). No `CallerIsManager` flag and no new group.

**D7. Audit.** `AuditAction` appends `ChannelAccountManagerSet = 17` and `ChannelAccountManagerCleared = 18`; `AuditTargetKind` appends `ChannelAccount = 4`. Rows: actor = caller, `TargetKind = ChannelAccount`, `TargetId` = account id, `TargetMemberId` = the new manager (set) or the removed manager (cleared), `DetailJson = {"channelAccountId":"<guid D>"}` (identifiers only). Replacing a manager writes one `Set` row. Written by the store inside the same transaction as the update (rollback together).

**D8. Collaborator and ports.** New `IChannelAccountManagerService` (1 method) implemented by `ChannelAccountManagerService`, injected into `OmnichannelService` as a sixth collaborator and exposed through `IOmnichannelService`. `ConversationWorkflowService` receives `IChannelAccountStore` (read-only `GetChannelAccountAsync`). `CallerAccessGuard` and **all routing types are not touched**; routing code never consults the manager rule (a manager cannot use `TakeConversation` to replace an assignee; the app's "assign" uses `SetConversationAssignees`).

**Wire delta (complete):**

| Item | Change | Golden manifest line after the change |
|:--|:--|:--|
| `0x400A SetChannelAccountManager` | new C2S packet | `0x400A Nx.Contracts.Omnichannel.C2S.SetChannelAccountManager \| 0:ChannelAccountId:Guid \| 1:ManagerMemberId:Guid` (insert between the `0x4008` and `0x4010` lines) |
| `ChannelAccountWire` | append `6:ManagerMemberId:Guid` | no manifest line changes (nested type) |
| `AuditAction` | append `17`, `18` | none |
| `AuditTargetKind` | append `ChannelAccount = 4` | none |

`WireProtocol.Version` stays `1`.

## Sequencing

- **60 (routing store/service split) runs in parallel.** Do **not** declare or edit `RoutingService`, `IRoutingService`, `IRoutingStore`, `PostgresRoutingStore`, `RoutingSql.cs`, `RoutingRecords.cs` or any routing handler. The manager rule is consulted only by `ConversationWorkflowService`; no routing port is added. Shared files with 60 are `OmnichannelComposition.cs` and `OmnichannelDataReaderMapper.cs`: touch only the `CreateOmnichannelService` method and `ReadAccountAsync`; do not reformat other lines, and whichever of 58/60 merges second rebases.
- **59 (deferred session opens) runs after 58.** In `PostgresChannelAccountStore.cs` open the new method's session exactly like the sibling methods at the time you write it (`OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct)`, `:40,88,114`); 59 converts all of them later.
- **61 depends on this prompt** (needs the packet, the `ChannelAccountWire` field, the socket method and the snapshot field).

## Tasks

### 1. Contracts

1. `OmnichannelOpCode.cs`: add `/// <summary>Client request appointing or clearing the manager of a channel account. Replies with <c>MutationResult</c>.</summary> public const ushort SetChannelAccountManager = 0x400A;` after `ReconnectChannelAccount`.
2. New `C2S/SetChannelAccountManager.cs`, copy the shape of `C2S/DisconnectChannelAccount.cs` (`[Packet] [GenerateFormatter] [SerializePackable(SerializeLayout.Explicit)] public sealed partial class SetChannelAccountManager : PacketBase<SetChannelAccountManager>, IPacketStaticOpcode`): `[SerializeOrder(0)] Guid ChannelAccountId` ("Channel account identifier."), `[SerializeOrder(1)] Guid ManagerMemberId` ("Member to appoint as manager, or <see cref=\"Guid.Empty\"/> to clear the manager.").
3. `ChannelAccountWire.cs`: append `[SerializeOrder(6)] public Guid ManagerMemberId { get; set; }` ("Appointed manager member, or <see cref=\"Guid.Empty\"/>."). Update the type summary only if it claims the wire carries no member data (it must still say: no session material, phone number or external identifier).
4. `AuditAction.cs`: append `ChannelAccountManagerSet = 17` and `ChannelAccountManagerCleared = 18` with summaries. `AuditTargetKind.cs`: append `ChannelAccount = 4`.
5. `wire-manifest.v1.txt`: add exactly the one line from the table, in opcode order. No other line changes.
6. New `ChannelAccountManagerContractTests.cs`: `SetChannelAccountManager_RoundTrips` (`SetChannelAccountManager.Deserialize(x.Serialize())` keeps both Guids), `SetChannelAccountManager_StaticOpCode_Is0x400A`, `ChannelAccountWire_ManagerMemberId_RoundTrips`, `ChannelAccountWire_DefaultManagerMemberId_IsEmpty`, `AuditAction_ChannelAccountManagerValues_AreSeventeenAndEighteen`, `AuditTargetKind_ChannelAccount_IsFour`. (`Version == 1` is already asserted in `ChannelAccountHealthContractTests`; do not duplicate it.)

### 2. Migration `0012_omni_channel_account_manager.sql`

Idempotent, no DML (forced RLS would fail closed without `nx.organization_id`), header comment like 0011:

1. `ALTER TABLE omni_channel_account ADD COLUMN IF NOT EXISTS manager_member_id uuid NULL;`
2. The composite foreign key `fk_omni_channel_account_manager` `(organization_id, manager_member_id) REFERENCES member (organization_id, id)`, added inside a `DO $$ … IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_omni_channel_account_manager') THEN ALTER TABLE … ADD CONSTRAINT … END IF; $$;` block (PostgreSQL has no `ADD CONSTRAINT IF NOT EXISTS`).
3. `CREATE INDEX IF NOT EXISTS ix_omni_channel_account_manager ON omni_channel_account (organization_id, manager_member_id) WHERE manager_member_id IS NOT NULL;`
4. Recreate the NOTIFY trigger: `DROP TRIGGER IF EXISTS trg_omni_channel_account_notify ON omni_channel_account;` then `CREATE TRIGGER trg_omni_channel_account_notify AFTER UPDATE OF state, state_reason, display_name, manager_member_id ON omni_channel_account FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_account();` (the function is unchanged; payload stays ids only).
5. `CREATE OR REPLACE FUNCTION nx_omni_clear_manager_on_member_disabled() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN UPDATE omni_channel_account SET manager_member_id = NULL, updated_at = now() WHERE organization_id = NEW.organization_id AND manager_member_id = NEW.id; RETURN NULL; END $$;` and `DROP TRIGGER IF EXISTS trg_member_disabled_clear_account_manager ON member; CREATE TRIGGER … AFTER UPDATE OF status ON member FOR EACH ROW WHEN (NEW.status = 3 AND OLD.status IS DISTINCT FROM 3) EXECUTE FUNCTION nx_omni_clear_manager_on_member_disabled();` — comment that `3` is `MemberStatus.Disabled`. Do not mark the function `SECURITY DEFINER` (it must run under the caller's tenant session so forced RLS still applies).
6. No new grants are needed (`nx_app` already has `SELECT, INSERT, UPDATE, DELETE` on `omni_channel_account`); the executor confirms by running the integration tests as `nx_app`.

`BaselineSchemaMigrationTests.cs`: add `OmnichannelAccountManagerResourceName = "Nx.Infrastructure.Migrations.Scripts.0012_omni_channel_account_manager.sql"`, append it to the `Assert.Equal([…], sqlResources)` list (`:95`), and add `OmnichannelAccountManagerMigration_AddsNullableColumnForeignKeyIndexAndTriggers` asserting the script text contains `manager_member_id uuid NULL`, `fk_omni_channel_account_manager`, `trg_omni_channel_account_notify`, `manager_member_id ON omni_channel_account`, `trg_member_disabled_clear_account_manager`, `NEW.organization_id` and does **not** contain `SECURITY DEFINER`.

### 3. Domain, port, store

1. `ChannelAccountRecord.cs`: add `public MemberId? ManagerMemberId { get; init; }` ("Member appointed to re-assign this account's conversations, or null.").
2. New `server/Nx.Domain/Omnichannel/ChannelAccountManagerChange.cs`: `public enum ChannelAccountManagerChange { NotFound = 0, Unchanged = 1, Applied = 2 }` with summaries (`NotFound` is also the answer for a manager that does not exist in the organization).
3. `IChannelAccountStore.cs`: add (this makes **8** methods, the allowed maximum)
   `Task<ChannelAccountManagerChange> SetChannelAccountManagerAsync(OrganizationId organizationId, Guid channelAccountId, MemberId? managerMemberId, MemberId actorMemberId, DateTimeOffset nowUtc, CancellationToken ct = default);`
4. `OmnichannelSql.cs`: append `manager_member_id` as the **last** column of `AccountColumns`; add `internal const string LockChannelAccountManager = """SELECT manager_member_id FROM omni_channel_account WHERE organization_id = $1 AND id = $2 FOR UPDATE;"""` and `SetChannelAccountManager = """UPDATE omni_channel_account SET manager_member_id = $3, updated_at = now() WHERE organization_id = $1 AND id = $2;"""`. Every statement carries `organization_id` (the SQL tenant guard test must stay green without allowlist changes).
5. `OmnichannelDataReaderMapper.ReadAccountAsync`: read ordinal 12 as a nullable Guid into `ManagerMemberId` (`new MemberId(guid)` when not null). Grep every caller of `ReadAccountAsync` and every statement that selects accounts positionally; only the four `AccountColumns` statements may exist.
6. `PostgresChannelAccountStore.SetChannelAccountManagerAsync`: one tenant session; `LockChannelAccountManager` → no row ⇒ `NotFound`; previous equals requested ⇒ `Unchanged` (no write, no audit); otherwise `SetChannelAccountManager`; build the audit `AuditLogEntry` with `AuditLogEntry.Create(organizationId, actorMemberId, action, nowUtc, targetMemberId: managerMemberId ?? previous, detailJson: string.Concat("{\"channelAccountId\":\"", channelAccountId.ToString("D"), "\"}"), targetKind: AuditTargetKind.ChannelAccount, targetId: channelAccountId)` with `action = ChannelAccountManagerSet` when a manager is given and `ChannelAccountManagerCleared` otherwise; insert it with `AuditLogWriter.InsertAuditLogAsync(session, organizationId, entry, ct)` (same assembly) **before** `CommitAsync`. Catch `PostgresException` with `SqlState == PostgresErrorCodes.ForeignKeyViolation` around the update, let the session roll back, and return `NotFound`. Return `Applied` after commit.
7. `InMemoryOmnichannelStore.cs` (test double): implement the method with the same three outcomes (no audit, no member check; the service validates members).

### 4. Service rule and collaborator

1. New `IChannelAccountManagerService` (`server/Nx.Abstractions/Omnichannel`): `Task<OpStatus> SetChannelAccountManagerAsync(RequestContext context, Guid channelAccountId, Guid managerMemberId, CancellationToken ct = default);` ("Appoints, replaces or clears (`Guid.Empty`) the manager of a channel account.").
2. New `ChannelAccountManagerService` (`server/Nx.Application/Omnichannel/Accounts/`), constructor `(IChannelAccountStore accounts, IMemberDirectoryReader members, CallerAccessGuard guard, TimeProvider time, ILogger logger)`, implementing D2 in the stated order. For the member check call `OrganizationMemberValidator.ValidateTargetMembersAsync(members, context.OrganizationId, [new MemberId(managerMemberId)], true, ct)` and map exactly as `SetAssigneesAsync` does (`Forbidden` → `Invalid`, `NotFound` stays). Call the store with `time.GetUtcNow()`; map `NotFound` → `OpStatus.NotFound`, `Unchanged`/`Applied` → `Ok`. After `Applied` write one `[LoggerMessage]`-style log through `OmnichannelLogging` (next free `EventId` in that file; fields: organization id, actor member id, channel account id, manager member id or `Guid.Empty`, no names). Do not publish realtime yourself (the NOTIFY trigger does).
3. `IOmnichannelService.cs` and `OmnichannelService.cs`: add the method and a sixth injected collaborator `IChannelAccountManagerService _accountManager` (constructor parameter order: `accounts, accountManager, sync, workflow, outbound, actions`). `OmnichannelService.cs` must stay ≤ 150 lines and keep the words `TimeProvider`, `ILogger`, `Persistence` out of the file.
4. `ConversationWorkflowService.SetAssigneesAsync`: replace the single gate with
   - `GateAsync(context, OmnichannelConversationRead)`; non-`Ok` → return it;
   - `if (!CallerAccessGuard.HasAssign(context))` → load the conversation with `_conversations.GetConversationAsync` and its account with `_accounts.GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId)`; when the conversation or account is `null`, or `account.ManagerMemberId != context.MemberId`, return `OpStatus.Forbidden`. (Do **not** call `_guard.CanSeeAsync`: assigning is the manager's job even when the visibility mode hides the conversation from lists.)
   - keep every later line (validation, cap, store write, publish). Add `IChannelAccountStore accounts` to the constructor and update `OmnichannelComposition.cs:62-64` (construct `ChannelAccountManagerService accountManager = new(stores.Accounts, memberDirectory, guard, time, logger);` and pass the new arguments) and `OmnichannelServiceComposer.cs`.
5. `OmnichannelHandlers.cs`: change the attribute of `HandleSetConversationAssigneesAsync` to `[RequirePermission(Permissions.OmnichannelConversationRead)]` and its summary to say the service decides (assign holders or the account manager). Add `HandleSetChannelAccountManagerAsync` for `0x400A` with the same attribute block as `HandleDisconnectChannelAccountAsync` (`GUEST`, encrypted, rate limit `(10, 10)`, timeout `5_000`, `[RequirePermission(Permissions.OmnichannelChannelAccountManage)]`), copying both Guids into locals before the first `await`, using `PacketReplies.ExecuteAuthenticatedMutationAsync(context, _registry, (_service, accountId, managerId), static (rc, state, ct) => state._service.SetChannelAccountManagerAsync(rc, state.accountId, state.managerId, ct))`.
6. `OmnichannelWireMapper.ToWire(ChannelAccountRecord)`: set `ManagerMemberId = account.ManagerMemberId?.Value ?? Guid.Empty`. Do not touch `RealtimePublisher` (the `with` copies already keep the field).

### 5. Socket client (`client/Nx.Socket`)

1. `ChannelAccountSnapshot`: append a last positional parameter `Guid ManagerMemberId = default` ("Appointed manager member, or `Guid.Empty`. Visible to every reader.") so existing constructor calls still compile.
2. `SocketSession.Omnichannel.cs` `CopyChannelAccount` (`:170-177`): pass `w.ManagerMemberId`.
3. `IOmnichannelSocketClient`: add `Task<OpStatus> SetChannelAccountManagerAsync(Guid channelAccountId, Guid managerMemberId, CancellationToken ct = default);` ("Appoints or clears (`Guid.Empty`) the manager of a channel account; needs channel account management.") and implement in `SocketSession.ChannelAccounts.cs` with `this.SendMutationAsync<SetChannelAccountManager>(req => PopulateSetChannelAccountManager(req, channelAccountId, managerMemberId), ct)` plus `internal static void PopulateSetChannelAccountManager(...)`, mirroring the Disconnect pair at `:28-29,48-49`.
4. New `SocketSessionChannelAccountManagerTests.cs` (pattern of `SocketSessionAdminTests.cs`): `PopulateSetChannelAccountManager_RoundTripsBothIds`, `CopyChannelAccount_ManagerMemberId_IsMapped`, `CopyChannelAccount_NoManager_IsEmptyGuid`.

### 6. Tests

`ChannelAccountManagerStoreIntegrationTests` (Testcontainers, real migrations, `[Trait("Category","Integration")]`; reuse `PostgresOmnichannelTestStores` and the member helpers of `MemberAdminStoreIntegrationTests`):
- `SetChannelAccountManager_ActiveMemberOfSameOrganization_PersistsAndWritesSetAudit` (audit row: action 17, `TargetKind = ChannelAccount`, `TargetId` = account, `TargetMemberId` = manager, detail contains only the account id).
- `SetChannelAccountManager_Replace_WritesOneSetAuditForTheNewManager`.
- `SetChannelAccountManager_Clear_WritesClearedAuditWithPreviousManagerAsTarget`.
- `SetChannelAccountManager_SameManager_ReturnsUnchangedAndWritesNoAudit`.
- `SetChannelAccountManager_MemberOfAnotherOrganization_ReturnsNotFoundAndKeepsColumn` (database foreign key; assert no audit row either).
- `SetChannelAccountManager_AccountOfAnotherOrganization_ReturnsNotFoundAndChangesNothing` (call with org B and org A's account id; org A's manager untouched).
- `UpsertChannelAccount_ReUpsertAfterRelogin_KeepsManager` and `SaveSessionMaterial_KeepsManager`.
- `ListChannelAccounts_ReturnsManagerMemberId`.
- `SetChannelAccountManager_Applied_NotifiesAccountChannelWithIdsOnly` (LISTEN `nx_omni_account`, bounded wait with `WaitAsync(TimeSpan.FromSeconds(10))`, payload equals `org:account` and contains no other text).
- `DisableMember_ClearsOnlyThatMembersManagerAssignmentsInTheSameOrganization` (two accounts of org A managed by the disabled member, one account of org A managed by another member, one account of org B; use `PostgresMemberAdministrationStore.DisableMemberAsync`; only the first two clear).
- `EnableMember_AfterDisable_DoesNotRestoreManager`.

`ChannelAccountManagerServiceTests` (in-memory): `Set_CallerWithoutManage_ReturnsForbidden`, `Set_InactiveCaller_ReturnsUnauthorized`, `Set_Supervisor_ActiveMember_ReturnsOkAndStoresManager`, `Set_EmptyAccountId_ReturnsInvalid`, `Set_UnknownAccount_ReturnsNotFound`, `Set_MemberOfAnotherOrganization_ReturnsNotFound`, `Set_InvitedOrDisabledMember_ReturnsInvalid`, `Set_EmptyManager_ClearsAndReturnsOk`, `Set_SameManager_ReturnsOk`.

`OmnichannelServiceTests` additions (follow the existing helpers near `:63`, `:520`): `SetAssignees_ManagerOfTheConversationsAccount_WithoutAssign_ReplacesAssignees`; `SetAssignees_ManagerOfAnotherAccount_ReturnsForbidden` (manager of A, conversation in B); `SetAssignees_AgentWhoIsNotManager_ReturnsForbidden`; `SetAssignees_UnknownConversationByNonAssigner_ReturnsForbiddenNotNotFound`; `SetAssignees_ManagerWithoutConversationRead_ReturnsForbidden`; `SetAssignees_ManagerNoLongerActive_ReturnsUnauthorized`; `SetAssignees_AfterManagerCleared_ReturnsForbidden`; `SetAssignees_ManagerStillCannotAssignInactiveOrForeignMembers` (`Invalid`, `NotFound` as for assign holders); `SetState_AccountManagerWithoutAssign_StillReturnsForbidden`; `StartZaloQrLogin_AccountManagerWithoutManage_ReturnsForbidden`; `ListChannelAccounts_AccountManagerWithoutManage_StillRedactsStateReason`.

`OmnichannelWebSocketIntegrationTests` additions (existing helpers `CallAsync`, `ExpectForbiddenAsync`; keep the existing assertions at `:978` and `:1018`, they still hold): `SetChannelAccountManager_Supervisor_ReturnsOkAndListShowsManager`; `SetChannelAccountManager_Agent_ReturnsForbiddenMutationResult` (`RequestOpCode == OmnichannelOpCode.SetChannelAccountManager`); `SetChannelAccountManager_SessionOfAnotherOrganization_ReturnsNotFound` (or store-level only, see Suspected); `SetConversationAssignees_AccountManagerAgent_ReturnsOk`; `SetConversationAssignees_AccountManagerOfAnotherAccount_ReturnsForbidden`; `ChannelAccountStatusChangedEvent_AfterAppointment_ReachesReaderWithManagerIdAndEmptyReason`.

`OmnichannelApplicationStructureTests.cs`: add `"IChannelAccountManagerService"` to `s_collaboratorInterfaces` and `"Accounts/ChannelAccountManagerService.cs"` to `s_serviceFiles`. Do not change any numeric limit.

### 7. Skill note

`.agents/skills/omnichannel/reference/routing-and-inbox.md`: add a short "Channel account manager" paragraph under "Assignment & auto-distribution": one optional manager per account, set with `SetChannelAccountManager` (`0x400A`, `channel_account.manage`), may call `SetConversationAssignees` for that account's conversations only, cleared on member disable, audited (actions 17/18), visibility modes unchanged.

## Constraints

- Skills: `omnichannel`, `identity-and-deployment` (isolation, audit), `nalix-core` (packets, opcode band, handler attributes), `csharp-aot` (2-line PPN Systems Apache-2.0 header on new files, explicit types / no `var`, `this.` on instance members, no `Nx`/`Omni` type prefixes, `[LoggerMessage]`-style logging with ids only, no `System.Security.Cryptography` in `server/`), `testing`, `review-gates`, `do-not-do`.
- Every new SQL statement carries `organization_id`; the appointment is validated against the **caller's** organization, never an id from the client; the composite foreign key is defense in depth, not the only check.
- Plausible wrong fix 1: widening `SetAssigneesAsync` to "any member of the account's inbox" or adding the manager to `omni-mgr`/visibility bypass. Wrong: the owner wants no visibility change and one named person per account.
- Plausible wrong fix 2: giving the appointed manager `channel_account.manage` semantics (re-login, reason, notices, `omni-acct-mgr`). Wrong by D4; that is an owner decision.
- Plausible wrong fix 3: leaving the handler on `[RequirePermission(Assign)]` and checking the manager only in the service (the manager would be refused before the service runs), or relaxing it and forgetting the service gate (any reader could assign). Both break the 4-case permission matrix; the Host tests above cover both.
- Plausible wrong fix 4: clearing the manager in C# inside `PostgresMemberAdministrationStore` (cross-module edit, misses other paths) or adding `ON DELETE SET NULL` (members are never deleted; disabling is an `UPDATE`).
- Do not add a second collaborator method to `IChannelAccountService`, raise any structure-test limit, add a second store method, or add `ManagerMemberId` to any packet other than `ChannelAccountWire`. Do not log names; do not put the manager id in push payloads.
- Wire: append-only; no reorder/retype of a shipped field; no `WireProtocol.Version` bump (`review-gates` protocol table, additive rows).
- Stay strictly inside `Declared paths`; any other edit is a blocker issue, not an ad-hoc change. Personal data: `manager_member_id` is an existing member id, no new personal-data field; state that as the Gate 5 N/A reason in the PR.

## Definition of done

- [ ] `SetChannelAccountManager` (`0x400A`) sent by a session holding `omnichannel.channel_account.manage` for an account of its organization and an active member of that organization returns `MutationResult` with `OpStatus.Ok`; `ListChannelAccountsReply.Accounts[i].ManagerMemberId` then equals the member id.
- [ ] The same packet from a session without `channel_account.manage` returns `MutationResult` with `OpStatus.Forbidden` and `RequestOpCode == 0x400A`; a manager id of another organization or an unknown account returns `OpStatus.NotFound`; a disabled or invited member returns `OpStatus.Invalid`; the database rejects a cross-organization `manager_member_id` (`SetChannelAccountManager_MemberOfAnotherOrganization_ReturnsNotFoundAndKeepsColumn` passes).
- [ ] `SetConversationAssignees` (`0x4018`) from a member holding only `conversation.read` + `conversation.handle` who is the manager of the conversation's account returns `OpStatus.Ok` and replaces the assignees; for a conversation of **another** account, for a non-manager agent, and for an unknown conversation it returns `OpStatus.Forbidden`; for an assign holder behaviour is unchanged (existing tests at `OmnichannelServiceTests.cs:520-527` pass untouched).
- [ ] `SetConversationState`, `TakeConversation`, `StartZaloQrLogin`, `ReconnectChannelAccount` by the account manager (no `assign`, no `manage`) still return `Forbidden`; `ListChannelAccountsReply` for that caller still has `StateReason == ""` and `CallerCanManage == false`.
- [ ] After `DisableMemberAsync` the member's accounts have `manager_member_id IS NULL` in the same organization only; re-enabling does not restore it; `audit_log` holds exactly one row per applied set/clear with actions 17/18 and no row for `Unchanged`.
- [ ] `ChannelAccountStatusChangedEvent` (`0x4801`) after an appointment reaches a reader (no `manage`) with `ManagerMemberId` set and `StateReason == ""`; the NOTIFY payload on `nx_omni_account` is `<org>:<account>` only.
- [ ] `wire-manifest.v1.txt` differs from master by exactly one added line (`0x400A …`); `WireManifestGoldenTests`, `ChannelAccountManagerContractTests`, `OmnichannelApplicationStructureTests`, `OmnichannelPersistenceStructureTests` (still 8 methods on `IChannelAccountStore`), `SqlTenantIsolationGuardTests` and `BaselineSchemaMigrationTests` pass.
- [ ] `git diff origin/master --stat` shows no file under a routing path (`RoutingService*`, `IRoutingService*`, `IRoutingStore*`, `PostgresRoutingStore*`, `RoutingSql*`, `OmnichannelRouting*`) and neither `Startup.cs` nor `Program.cs`.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)` (tests: `Failed: 0`).

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj -c Release
dotnet build contracts/Nx.Contracts.Identity/Nx.Contracts.Identity.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

Integration tests need Docker (Testcontainers). If Docker is unavailable, run the rest, say so in the PR, and do not tick the integration DoD items.

## Out of scope

- Portal manager picker, `Audit_*` strings for actions 17/18, Avalonia gating of the assign controls (prompt 61).
- Any change to routing (`TakeConversation`, auto-distribution, availability, visibility modes), to `CallerAccessGuard`, `RealtimePublisher`, `Startup.cs`, `Program.cs`, identity stores, or role defaults (Supervisor keeps `channel_account.manage`).
- Letting the manager re-login, reconnect, see the state reason, receive re-login notices, change state or tags, or see more conversations than today.
- Several managers per account, a manager per conversation, per-account visibility or ACLs, push notifications about appointments, auditing of other channel-account commands (login, disconnect, routing settings).
