# 32 — Zalo account health: reason-less send guard, manager re-login notice, working re-login, runtime cleanup

> **Type:** feat
> **Scope:** `satellites/Nx.Connector.Zalo` runtime + commands, `server/omnichannel` accounts, `client/Nx.Socket`, `app/Nx.Shell`, `ui/` composer (shared: wire contracts + golden manifest, localization resx)
> **Depends on:** 9, 12, 15, 17, 18, 19, 22, 24, 25
> **Dispatch gate:** dispatch this prompt **only after prompts 18 and 19 are merged to `master`**. Both rewrite files this prompt edits (`satellites/Nx.Connector.Zalo/**`, `server/Nx.Application/Omnichannel/**`, `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs`, `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`). Every `path:line` below was read at `origin/master` `a9d7417` (before 18/19). **First step of the executor: `git fetch origin master` and re-verify every cited line; follow the code, not the line number. If a cited fact is no longer true, stop and open a `blocked` issue.**
> **Branch:** `feat/32-zalo-account-health-relogin-and-send-guard`
> **Migration:** none needed. If the executor finds one is unavoidable, the number must be `0011` or later (`0008` is prompt 18, `0009` is prompt 19, `0010_audit_log_targets.sql` exists) and it is a blocker issue first, because no migration path is declared.
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/C2S/StartZaloQrLogin.cs`
> - `contracts/Nx.Contracts.Omnichannel/S2C/ListChannelAccountsReply.cs`
> - `contracts/Nx.Contracts.Omnichannel/Accounts/ZaloQrLoginStatus.cs`
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/ChannelAccountHealthContractTests.cs`
> - `server/Nx.Abstractions/Omnichannel/IOmnichannelService.cs`
> - `server/Nx.Abstractions/Omnichannel/ListChannelAccountsResult.cs`
> - `server/Nx.Abstractions/Persistence/IOmnichannelStore.cs`
> - `server/Nx.Application/Omnichannel/OmnichannelService.cs`
> - `server/Nx.Application/Omnichannel/OmnichannelLogging.cs`
> - `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore.Accounts.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs`
> - `server/Nx.Handlers/Realtime/RealtimePublisher.cs`
> - `server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs`
> - `satellites/Nx.Connector.Zalo/Commands/ZaloCommandProcessor.cs`
> - `satellites/Nx.Connector.Zalo/Runtime/ZaloRuntimeRegistry.cs`
> - `satellites/Nx.Connector.Zalo/Runtime/ZaloConnectorSupervisor.cs`
> - `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs`
> - `satellites/Nx.Connector.Zalo/Internal/Logging.cs`
> - `client/Nx.Socket/Abstractions/IOmnichannelSocketClient.cs`
> - `client/Nx.Socket/Session/SocketSession.Omnichannel.cs`
> - `client/Nx.Socket/Omnichannel/ChannelAccountSnapshot.cs`
> - `client/Nx.Socket/Omnichannel/ListChannelAccountsOutcome.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.Omnichannel.cs`
> - `app/Nx.Shell/Services/OmnichannelModelMapper.cs`
> - `ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Models/ConversationRoomItem.cs`
> - `ui/Nx.UI.Core/Models/ChannelAccountNoticeItem.cs`
> - `ui/Nx.UI.Core/Services/ShowcaseWorkspaceSession.Omnichannel.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Composer.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Omnichannel.cs`
> - `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml`
> - `ui/Nx.UI.Components/Views/ConversationListView.axaml`
> - `tests/satellites/Nx.Connector.Zalo.Tests/**`
> - `tests/server/Nx.Application.Tests/OmnichannelServiceTests.cs`
> - `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/client/Nx.Socket.Tests/SocketSessionOmnichannelAccountTests.cs`
> - `tests/app/Nx.UI.Tests/**`
> - `.agents/skills/omnichannel/reference/zalo-personal.md`
> - `docs/execution/32-zalo-account-health-relogin-and-send-guard.md`

## Context

The owner runs several Zalo personal accounts in one organization. Three things must hold:

1. A reply always leaves through the Zalo account its conversation belongs to, never through another account. This already holds by construction; this prompt adds tests that lock it in.
2. When a Zalo account is logged out, agents see that sending is not possible, **without any reason** (no state name, no reason code). Internal notes keep working.
3. Members holding `omnichannel.channel_account.manage` are told which account needs to be logged in again, so they do it on the web portal. Re-login must restore the **same** `omni_channel_account` row so every conversation stays attached.

Today the reason leaks to every agent, the app shows nothing, re-login of an existing account cannot succeed, and a runtime that ends itself keeps its Zalo-uid lease. `AGENTS.md` locks the transport (Nalix packets only), the connector seam (PostgreSQL tables + `LISTEN/NOTIFY` only) and per-organization isolation; none of that changes.

Owner decisions that are **not** open for change in this prompt: role defaults stay as they are (Supervisor keeps `omnichannel.channel_account.manage`); there is **no** per-account visibility restriction — anyone with omnichannel permission sees conversations of all accounts.

## Findings

All verified at `origin/master` `a9d7417` unless marked Suspected.

**Outbound account binding (already correct)**

- Verified: an outbound job takes `channel_account_id` from the locked conversation row, not from the client — `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs:253-258` (`LockConversationById`), `:282-286` (`InsertOutboundJob`), `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore.Outbound.cs:232-311`. `SendReply` (`0x4014`) carries no account id — `contracts/Nx.Contracts.Omnichannel/C2S/SendReply.cs:22-40`.
- Verified: the connector claims jobs per `(organization_id, channel_account_id)` — `OmnichannelSql.cs:288-304` — and sends with the session of the **job's** account — `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs:93` (`_sessions.GetSession(job.ChannelAccountId)`), failing `account_not_active` when the account is not `Active` or has no session (`:93-98`).
- Verified: no test proves a job of account A cannot be sent by account B's session (`tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundSenderTests.cs` has one account only, lines 23-40).

**Account state and the reason leak**

- Verified: `ChannelAccountState : byte` is `Connecting = 1, Active = 2, Degraded = 3, NeedsRelogin = 4, Disabled = 5` — `contracts/Nx.Contracts.Omnichannel/Accounts/ChannelAccountState.cs:9-25`.
- Verified: the connector writes `NeedsRelogin` with a machine reason (`session_expired`, `duplicate_connection`, `session_unreadable`, `listener_stopped`, `listener_failed`) — `satellites/Nx.Connector.Zalo/Runtime/ZaloAccountRuntime.cs:166,176,201,211,238,352,355,368-378`.
- Verified: `SendReplyAsync` returns `OpStatus.Unavailable` for **every** state other than `Active` (so also `Connecting`, `Degraded`, `Disabled`) — `server/Nx.Application/Omnichannel/OmnichannelService.cs:269-280`. A test exists: `tests/server/Nx.Application.Tests/OmnichannelServiceTests.cs:257`.
- Verified: `AddInternalNoteAsync` never reads the account state and never creates an outbound job — `OmnichannelService.cs:296-329`. Notes are posted with `AddInternalNote` (`0x4016`) and answered with `PostMessageReply` (`0x4015`).
- Verified: `ChannelAccountStatusChangedEvent` (`0x4801`) carries a full `ChannelAccountWire` including `StateReason` and is multicast to the group `omni:{org}` — `server/Nx.Handlers/Realtime/RealtimePublisher.cs:452-471`, `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs:36-48`. That group holds every connection with `omnichannel.conversation.read` — `RealtimePublisher.cs:77-86` and `:322-329`. So agents receive the reason today.
- Verified: the event is produced by a trigger `AFTER UPDATE OF state, state_reason, display_name` (payload is ids only) and relayed by the Host — `server/Nx.Infrastructure/Migrations/Scripts/0004_omnichannel_realtime.sql:33-44`, `server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs:179-186`. The trigger fires on every such `UPDATE`, also when the value did not change.
- Verified: no production client subscribes to `ChannelAccountStatusChangedEvent` or `ZaloQrLoginUpdatedEvent` (`0x4800`); only tests do (`tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs:602-607`). `client/Nx.Socket/Abstractions/IOmnichannelSocketClient.cs:62-66` has two subscriptions (messages, conversation changes) and no account call.
- Verified: `ListChannelAccounts` (`0x4004`) requires `omnichannel.channel_account.manage` in the handler and in the service — `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs:93-128`, `OmnichannelService.cs:133-145`. Agents cannot call it; tests assert that — `OmnichannelWebSocketIntegrationTests.cs:752`. The account state is persisted (`omni_channel_account.state`, `0002_omnichannel.sql:27-42`) and returned by this query, so a manager who was offline can read it at next sign-in.
- Verified: the app holds no organization permission set (no `HasPermission` / `EffectivePermissions` use under `app/` or `ui/`). The client cannot decide by itself whether the member is a manager.

**Client**

- Verified: `ConversationWire.ChannelAccountId` exists (`contracts/Nx.Contracts.Omnichannel/Inbox/ConversationWire.cs:23-25`) and reaches `OmniConversationSnapshot.ChannelAccountId` (`client/Nx.Socket/Session/SocketSession.Omnichannel.cs:156-159`), but `OmnichannelModelMapper.MapConversation` drops it — `app/Nx.Shell/Services/OmnichannelModelMapper.cs:42-64`.
- Verified: the send path throws the status away: any non-`Ok` outcome becomes `MessageDeliveryState.Failed` — `app/Nx.Shell/Services/SocketWorkspaceSession.Omnichannel.cs:405-449`.
- Verified: `CanSendMessage` has no account logic — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs:613-615`; note mode is `IsInternalNoteMode` (`:587`); the send command is `WorkspaceViewModel.Composer.cs:17-124`; a second send path is `SendPlainMessageDirectAsync` (`:474-487`).
- Verified: rooms are cached as JSON (`ui/Nx.UI.Core/LocalStore/LocalStoreJsonContext.cs:10`), so a new `init` property on `ConversationRoomItem` needs no SQLite schema change.
- Verified: `_loc.Get("Key")` reads a resx key directly (`WorkspaceViewModel.cs:658-672`); `LocalizationService.Strings.cs` does not need a new member.

**Re-login is broken**

- Verified: `StartZaloQrLogin` (`0x4000`) has no fields — `contracts/Nx.Contracts.Omnichannel/C2S/StartZaloQrLogin.cs:13-20` — and the service never sets `ConnectorCommandRecord.ChannelAccountId` for it — `OmnichannelService.cs:70-96`. The connector's re-login branch `if (command.ChannelAccountId is { } existingId)` is therefore unreachable — `satellites/Nx.Connector.Zalo/Commands/ZaloCommandProcessor.cs:219-238`.
- Verified (by reading; not executed): with no target, the connector inserts a **new** account id with the scanned uid — `ZaloCommandProcessor.cs:239-255`. `UpsertChannelAccount` only handles a conflict on `(organization_id, id)` — `OmnichannelSql.cs:57-67` — so the unique index `ux_omni_channel_account_external (organization_id, channel_kind, external_account_uid)` (`0002_omnichannel.sql:44-46`) throws, and the fault barrier writes `failed` / `internal_error` — `ZaloCommandProcessor.cs:94-109`.
- Verified: a uid mismatch on a targeted re-login is reported as `failed` with reason `uid_mismatch` and nothing is saved — `ZaloCommandProcessor.cs:229-234`. The Host maps `failed` to `ZaloQrLoginStatus.Failed` — `OmnichannelEventRelay.cs:79-92` — so the caller cannot tell a wrong account from any other failure.

**Runtime that ends itself**

- Verified: a runtime that reaches a terminal state cancels itself and its run task completes — `ZaloAccountRuntime.cs:368-378`, `:178-193` — but nothing removes its entry from `ZaloRuntimeRegistry._entries` and nothing releases the uid lease; only `StartAsync`, `StopAsync`, `StopAllAsync` do — `satellites/Nx.Connector.Zalo/Runtime/ZaloRuntimeRegistry.cs:70-165`.
- Verified — **the audit claim "not restored until process restart" is only partly true**: in the same process a later `StartAsync` for that account first stops and replaces the dead entry (`ZaloRuntimeRegistry.cs:75-79`), so a re-login handled by the same replica does restart it. The real defects are:
  - the advisory-lock lease stays held, so another replica can never start the account (`:93-97`);
  - `RestoreRuntimesAsync` skips every managed account (`satellites/Nx.Connector.Zalo/Runtime/ZaloConnectorSupervisor.cs:133-136`), so a runtime whose run task ended **without** writing a terminal state (for example the state write itself failed) stays dead with state `Active` until the process restarts, and its jobs fail `account_not_active`.
- Verified: the dead entry is kept on purpose so the sweep still claims and fails that account's pending jobs — `ZaloRuntimeRegistry.cs:52-54`, `ZaloConnectorSupervisor.cs:99-102`. Removing the entry without replacing this would leave jobs pending forever.

**Roles and wire rules**

- Verified: Owner `*`; Administrator and Supervisor `omnichannel.*`; `omni-agent` has `conversation.read`, `conversation.handle`, `note.write` — `server/Nx.Domain/Identity/SystemRoleCatalog.cs:49-141`. Unchanged by this prompt.
- Verified: the two skills disagree on appended fields. `.agents/skills/review-gates/SKILL.md:70-71` calls a new packet and a field appended with a higher `SerializeOrder` **additive** (golden appends only, no version bump); `.agents/skills/nalix-core/reference/packets-and-opcodes.md:62-64` calls an appended field breaking after release. Nx has not shipped a release and prompts 14 and 17 appended fields this way. This prompt follows `review-gates`: `WireProtocol.Version` stays `1` (`contracts/Nx.Contracts.Common/WireProtocol.cs:15`), client and server ship together.
- Verified: contract round-trip tests use `T.Deserialize(x.Serialize())` — `tests/contracts/Nx.Contracts.Tests/ProtocolContractGuardTests.cs:169`. Socket mapping tests use `internal static` helpers on `SocketSession` — `tests/client/Nx.Socket.Tests/SocketSessionAdminTests.cs:20-60`.
- Verified: the push pipeline is a separate satellite fed by a message outbox (`satellites/Nx.FCM/**`, `server/Nx.Abstractions/Persistence/IPushDeliveryStore.cs`). A push for account health is not "a few lines"; it is out of scope.
- Suspected: Zalo.Net raises `DuplicateConnection` on the old listener when the same uid logs in again. Not needed for correctness here: `StartAsync` awaits the old runtime's disposal (`ZaloRuntimeRegistry.cs:75-79,154-165`) before the new runtime writes `Active` (`ZaloAccountRuntime.cs:148-150`). Check: the test in Task 5 (`Relogin_TargetedSameUid_…`) ends with state `Connecting` or `Active`, never `NeedsRelogin`.
- Suspected: the Host test fixture can change a signed-in member's permissions. Check: search `NotifyMemberPermissionsChangedAsync` (`RealtimePublisher.cs:298`) and the prompt-27 role commands in `tests/server/Nx.Host.Tests/`. One of the two must be used for the downgrade test in Task 7.

## Design (fixed — do not redesign)

**D1. Reason-less signal: no new packet, redact at the server.** `ChannelAccountStatusChangedEvent` (`0x4801`) and `ListChannelAccountsReply` (`0x4005`) keep their shape. A caller or connection **without** `omnichannel.channel_account.manage` gets every `ChannelAccountWire` with `StateReason = ""` and `LastConnectedAtUnixMs = 0`. `ChannelAccountId`, `Kind`, `DisplayName` and `State` are sent to every reader. The client turns `State` into one boolean and never shows the state.

**D2. `ListChannelAccounts` (`0x4004`) becomes readable with `omnichannel.conversation.read`**, redacted as in D1. One field is appended: `ListChannelAccountsReply.CallerCanManage` (`bool`, `SerializeOrder(2)`), computed by the server, because the app has no permission set of its own.

**D3. Re-login.** One field is appended: `StartZaloQrLogin.ChannelAccountId` (`Guid`, `SerializeOrder(0)`; `Guid.Empty` = no target). One enum value is appended: `ZaloQrLoginStatus.AccountMismatch = 9`. The connector also resolves an untargeted login by scanned uid inside the organization.

**Wire delta (complete):**

| Item | Change | Golden manifest line after the change |
|:--|:--|:--|
| `0x4000 StartZaloQrLogin` | append `0:ChannelAccountId:Guid` | `0x4000 Nx.Contracts.Omnichannel.C2S.StartZaloQrLogin \| 0:ChannelAccountId:Guid` |
| `0x4005 ListChannelAccountsReply` | append `2:CallerCanManage:Boolean` | `… \| 1:Accounts:ChannelAccountWire[] \| 2:CallerCanManage:Boolean` |
| `ZaloQrLoginStatus` | append `AccountMismatch = 9` | (enum values are not in the manifest) |

No new opcode. No other packet changes. `WireProtocol.Version` stays `1`.

## Tasks

### 1. Contracts

1. `StartZaloQrLogin.cs`: add `[SerializeOrder(0)] public Guid ChannelAccountId { get; set; }` with the summary "Channel account to log in again, or `Guid.Empty` to connect an account."
2. `ListChannelAccountsReply.cs`: add `[SerializeOrder(2)] public bool CallerCanManage { get; set; }` with the summary "Whether the caller holds channel account management."
3. `ZaloQrLoginStatus.cs`: append `AccountMismatch = 9` with the summary "The scanned Zalo account is not the targeted channel account; nothing was changed."
4. `wire-manifest.v1.txt`: change exactly the two lines of the table above (append at line end only). No other line may change.
5. New `tests/contracts/Nx.Contracts.Tests/ChannelAccountHealthContractTests.cs`:
   - `StartZaloQrLogin_ChannelAccountId_RoundTrips` — `StartZaloQrLogin.Deserialize(x.Serialize())` keeps a non-empty id.
   - `ListChannelAccountsReply_CallerCanManage_RoundTrips` — keeps `true`, one account, and `Status`.
   - `ZaloQrLoginStatus_AccountMismatch_IsNine` — `(byte)ZaloQrLoginStatus.AccountMismatch == 9` and values `0..8` keep their names.
   - `WireProtocol_Version_IsStillOne`.

### 2. Server store

1. `IOmnichannelStore.cs`: add
   `Task<ChannelAccountRecord?> FindChannelAccountByExternalUidAsync(OrganizationId organizationId, ChannelKind kind, string externalAccountUid, CancellationToken ct = default);`
2. `OmnichannelSql.cs`: add `internal const string FindChannelAccountByExternalUid` = `SELECT {AccountColumns} FROM omni_channel_account WHERE organization_id = $1 AND channel_kind = $2 AND external_account_uid = $3;`
3. `PostgresOmnichannelStore.Accounts.cs`: implement it with the same organization session helper and row mapper as `GetChannelAccountAsync`.
4. `InMemoryOmnichannelStore.cs`: implement it (ordinal uid comparison, same organization only).
5. `PostgresOmnichannelStoreIntegrationTests.cs`, add:
   - `FindChannelAccountByExternalUid_SameUidInTwoOrganizations_ReturnsOnlyTheCallersRow`.
   - `ClaimOutboundJobs_ForAnotherAccountOfTheSameOrganization_ClaimsNothing` — two accounts A and B in one organization, one reply appended in a conversation of A; `ClaimOutboundJobsAsync(org, B, 20)` returns 0 rows; `ClaimOutboundJobsAsync(org, A, 20)` returns 1 row whose `ChannelAccountId == A`.
   - `AppendOutboundMessage_JobCarriesTheConversationsChannelAccount` — the claimed job's `ChannelAccountId` equals the conversation's.
   If a test with the same assertion already exists after prompts 18/19, extend it instead of duplicating.

### 3. Server service and handlers

1. `IOmnichannelService.StartZaloQrLoginAsync` gains a parameter: `(RequestContext context, Guid channelAccountId, CancellationToken ct = default)`.
2. `OmnichannelService.StartZaloQrLoginAsync` (`OmnichannelService.cs:70-96`), after the existing `GateAsync(…ChannelAccountManage…)`:
   - when `channelAccountId != Guid.Empty`: load `GetChannelAccountAsync(context.OrganizationId, channelAccountId)`; when it is `null` or `Kind != ChannelKind.ZaloPersonal`, return `new StartZaloQrLoginResult(OpStatus.NotFound, Guid.Empty)` and create no command;
   - set `ChannelAccountId = channelAccountId` on the `ConnectorCommandRecord` (`null` when `Guid.Empty`);
   - any account state is accepted, including `Disabled` and `Active` (a manager-requested QR login is an explicit human action).
3. `OmnichannelHandlers.HandleStartZaloQrLoginAsync` (`OmnichannelHandlers.cs:40-73`): copy `context.Packet.ChannelAccountId` into a local before the first `await` and pass it. Keep `[RequirePermission(Permissions.OmnichannelChannelAccountManage)]`.
4. `ListChannelAccountsResult`: add a third member `bool CallerCanManage`.
5. `OmnichannelService.ListChannelAccountsAsync` (`OmnichannelService.cs:133-145`):
   - gate on `Permissions.OmnichannelConversationRead` instead of `OmnichannelChannelAccountManage`;
   - `bool canManage = context.Permissions.HasPermission(Permissions.OmnichannelChannelAccountManage);`
   - when `!canManage`, return copies with `StateReason = string.Empty` and `LastConnectedAt = null` (`record with { … }`); the redaction lives in the service so no caller path can skip it;
   - return `new ListChannelAccountsResult(OpStatus.Ok, accounts, canManage)`; every failure path returns `CallerCanManage = false`.
6. `OmnichannelHandlers.HandleListChannelAccountsAsync` (`OmnichannelHandlers.cs:93-128`): change the attribute to `[RequirePermission(Permissions.OmnichannelConversationRead)]` (same pattern as `SyncConversations`, `:166-172`) and set `reply.CallerCanManage = state.Status == OpStatus.Ok && state.CallerCanManage`.
7. `SendReplyAsync` and `AddInternalNoteAsync`: **no behaviour change.** Do not add an account check to notes.
8. Logging: if a log line is added for a targeted login, add a `[LoggerMessage]` method to `OmnichannelLogging.cs` with ids only (organization, member, command, channel account).

### 4. Server realtime

1. `RealtimePublisher.cs`: add a third omnichannel group next to the two at `:745-750`:
   `private static string FormatOmnichannelAccountManagerGroup(OrganizationId organizationId) => string.Concat("omni-acct-mgr:", organizationId.Value.ToString("N"));`
   Membership rule: the connection has `omnichannel.conversation.read` **and** `omnichannel.channel_account.manage`. Maintain it in both places that maintain the other two groups: `JoinAuthenticatedGroupsAsync` (`:77-86`, add only) and `NotifyMemberPermissionsChangedAsync` (`:322-339`, add or remove).
2. `PublishChannelAccountStatusChangedAsync` (`:452-471`), same signature:
   - first packet: `OmnichannelWireMapper.ToWire(account with { StateReason = string.Empty, LastConnectedAt = null })` multicast to `FormatOmnichannelGroup`;
   - second packet (a separate `PacketFactory<…>.Acquire()` lease): the full `ToWire(account)` multicast to `FormatOmnichannelAccountManagerGroup`.
   Managers therefore receive two events for one change, redacted first and full second; both carry the same `State`. Document this in the method's XML doc. Never send the full packet to `FormatOmnichannelGroup`.
3. `OmnichannelEventRelay.MapStatus` (`OmnichannelEventRelay.cs:79-92`): add `"ACCOUNT_MISMATCH" => ZaloQrLoginStatus.AccountMismatch`.
4. `ZaloQrLoginUpdatedEvent` delivery stays requester-only (`RealtimePublisher.cs:477-512`).

### 5. Connector: re-login

In `ZaloCommandProcessor.CompleteLoginAsync` (`ZaloCommandProcessor.cs:191-275`), after `LoginWithSessionAsync` succeeded and `confirmed = session.Material`:

1. Resolve the target account:
   - targeted (`command.ChannelAccountId is { } existingId`): keep the existing load and the `account_not_found` failure;
   - untargeted: `ChannelAccountRecord? byUid = await _store.FindChannelAccountByExternalUidAsync(command.OrganizationId, ChannelKind.ZaloPersonal, confirmed.Uid, ct)`; when found, treat it exactly like a targeted re-login of `byUid.Id`.
2. Targeted and `existing.ExternalAccountUid != confirmed.Uid` (ordinal): finish `ConnectorCommandState.Failed` with `new ConnectorCommandResultPayload("account_mismatch", null, 0, existingId, null, "uid_mismatch")`. Save nothing, change no state, stop no runtime. This replaces the `failed` status at `:232`.
3. Re-login (targeted or resolved by uid): `accountId = existing.Id`, `accountName = existing.DisplayName`, `relogin = true`. Then the existing tail runs unchanged: `SaveSessionMaterialAsync`, `SetChannelAccountStateAsync(…, Connecting, "relogin")`, `_runtimes.StartAsync(org, accountId, backfill: true)`, then `connected` or `listener_unavailable`.
4. Only when no account has that uid in the organization: the existing create path (`:239-255`).
5. `internal_error` must no longer be reachable by scanning a uid that already has an account.

Tests in `tests/satellites/Nx.Connector.Zalo.Tests/ZaloCommandProcessorTests.cs` (real store through `PostgresFixture`, as today):

- `Relogin_TargetedSameUid_RestoresTheSameAccountRow_AndStartsWithBackfill` — account in `NeedsRelogin` with a conversation; after the command: the account id is unchanged, the conversation still has that `channel_account_id`, exactly one `omni_channel_account` row has that uid, state is `Connecting`, `_runtimes.Received(1).StartAsync(org, accountId, true, …)`, result status `connected` with that account id.
- `QrLogin_UntargetedScanOfExistingUid_ReusesThatAccountRow` — same assertions with `command.ChannelAccountId == null`; result reason is not `internal_error`.
- `Relogin_WithDifferentUid_IsAccountMismatch_AndChangesNothing` — replace the existing test at `:83`: status `account_mismatch`, reason `uid_mismatch`, stored material bytes unchanged, `external_account_uid` unchanged, state unchanged, `_runtimes.DidNotReceiveWithAnyArgs().StartAsync(…)`.
- `QrLogin_UidThatExistsOnlyInAnotherOrganization_CreatesANewAccountHere` — the other organization's row is untouched.
- `Relogin_OfDisabledAccount_SetsConnectingAndStarts`.

### 6. Connector: runtime cleanup and the job drain

1. `ZaloRuntimeRegistry.StartAsync` (`ZaloRuntimeRegistry.cs:99-105`): keep the created `Entry` in a local and, after `runtime.Start()`, call `_ = this.ObserveCompletionAsync(entry);`.
2. New `private async Task ObserveCompletionAsync(Entry entry)`:
   - await `entry.Runtime.Completion`, swallowing its exception;
   - `await _gate.WaitAsync(CancellationToken.None)` (catch `ObjectDisposedException` and return: the process is shutting down);
   - only when `_entries.TryGetValue(id, out Entry? current) && ReferenceEquals(current, entry)`: remove it and `await this.StopCoreAsync(entry, CancellationToken.None)` (disposes the runtime, releases the uid lease once), then log `RuntimeRemoved(channelAccountId)`;
   - release the gate in `finally`.
   The reference check makes the observer a no-op when `StartAsync`, `StopAsync`, `StopAllAsync` or `OnLeasesLost` already replaced or removed the entry, so the lease is never released twice.
3. Update the `ManagedAccounts` XML doc (`:52-54`): it now lists running runtimes only.
4. `Logging.cs`: add `[LoggerMessage]` methods `RuntimeRemoved(Guid channelAccountId)` and `PendingJobsFailed(Guid channelAccountId, int count)`; ids and counts only.
5. `ZaloOutboundSender`: add
   `public async Task FailPendingAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)`
   — under the same per-account gate as `ProcessAccountAsync`, claim with `ClaimOutboundJobsAsync(organizationId, channelAccountId, ClaimLimit, ct)` and fail each with `FailAsync(…, "account_not_active", retryable: false, …)`. It never reads a session and never calls `IZaloSessionApi`.
6. `ZaloConnectorSupervisor.RestoreRuntimesAsync` (`ZaloConnectorSupervisor.cs:126-144`), for each registered account that is **not** managed, using the account record it already loads:
   - state `Active`, `Degraded` or `Connecting`: `StartAsync` as today (this now also restarts a runtime that died without a terminal state, and an account whose re-login ended `listener_unavailable`);
   - state `NeedsRelogin` or `Disabled`: `await _sender.FailPendingAsync(organizationId, accountId, ct)`.
   Never call `FailPendingAsync` for an account whose state is `Active`, `Degraded` or `Connecting`: another replica may own it.
7. The outbound notification path (`:160-166`) stays as is.

Tests:

- New `tests/satellites/Nx.Connector.Zalo.Tests/ZaloRuntimeRegistryTests.cs` (substitutes as in `ZaloAccountRuntimeTests.cs:22-54`, plus a substitute `IZaloLeaseManager` whose `TryAcquireAsync` returns `true`; wait on a `TaskCompletionSource` completed from the `ReleaseAsync` substitute callback with a bounded `WaitAsync`, no sleeps):
  - `RuntimeThatEndsItself_IsRemoved_AndItsLeaseReleasedOnce` — `LoginWithSessionAsync` throws `ZaloApiException`; then `IsManaged(account) == false`, `ManagedAccounts` is empty, `ReleaseAsync("uid-1", …)` received exactly once.
  - `StartAfterSelfTermination_AcquiresTheLeaseAgain_AndRuns` — a second `StartAsync` returns `true`; `TryAcquireAsync` received twice.
  - `StopAsync_AfterSelfTermination_DoesNotReleaseTwice`.
  - `ReplacedEntry_IsNotRemovedByTheOldRuntimesObserver` — start, start again (replacement), let the first runtime's completion be observed: the account is still managed.
- `ZaloOutboundSenderTests.cs`, add (two accounts A and B in one organization):
  - `JobOfAccountA_WhenANeedsRelogin_IsNeverSentWithAccountBsSession` — A is `NeedsRelogin`, B is `Active` with a session; the store returns A's job only for `(org, A)`; after `ProcessAccountAsync(org, A)` and `ProcessAccountAsync(org, B)`: `_api.DidNotReceiveWithAnyArgs().SendTextAsync(…)` (and no image send added by prompt 18), `FailOutboundJobAsync(org, jobA.Id, "account_not_active", null, …)` received once.
  - `JobOfAccountA_WhenAHasNoSessionHere_IsNotSentWithAccountBsSession` — A is `Active` in the store but `_sessions.GetSession(A)` is `null`; same assertions, plus `_sessions.DidNotReceive().GetSession(B)` while A's job is delivered.
  - `JobOfAccountA_IsSentWithAccountAsSession` — the session object passed to the send call is A's, not B's.
  - `FailPending_FailsEveryClaimedJob_WithoutTouchingZalo`.
- New `tests/satellites/Nx.Connector.Zalo.Tests/ZaloConnectorSupervisorTests.cs` through the public `SweepAsync`:
  - `Sweep_UnmanagedAccountInNeedsRelogin_FailsItsPendingJobs_AndStartsNothing`.
  - `Sweep_UnmanagedActiveAccount_IsStarted_AndItsJobsAreNotFailedByTheDrain`.

### 7. Server tests

`OmnichannelServiceTests.cs`:

- `StartZaloQrLogin_WithChannelAccountId_QueuesACommandTargetingThatAccount`.
- `StartZaloQrLogin_UnknownForeignOrNonZaloAccount_IsNotFound_AndQueuesNothing` (three cases: random id, account of another organization, a `FacebookPage` account).
- `ListChannelAccounts_Agent_GetsStatesWithoutReasonOrLastConnected_AndCannotManage` — account in `NeedsRelogin` / `"session_expired"`; with `conversation.read` only: `Status == Ok`, `State == NeedsRelogin`, `StateReason == ""`, `LastConnectedAt == null`, `CallerCanManage == false`.
- `ListChannelAccounts_Manager_GetsTheReason_AndCanManage`.
- `ListChannelAccounts_WithoutConversationRead_IsForbidden`.
- Turn `SendReply_ChannelAccountNotActive_IsUnavailable` (`:257`) into a `[Theory]` over `Connecting`, `Degraded`, `NeedsRelogin`, `Disabled`; each returns `OpStatus.Unavailable` and `_store.OutboundJobs` stays empty.
- `AddInternalNote_WhileAccountNeedsRelogin_Succeeds_AndCreatesNoOutboundJob`.
- Keep `ListChannelAccounts_Admin_ReturnsOnlyOwnOrganization` green.

`OmnichannelWebSocketIntegrationTests.cs` (real `SocketSession` clients over WebSocket, the second fixture class that starts the host):

- `ChannelAccountStatusChanged_Agent_GetsStateWithoutReason_ManagerGetsTheReason` — set the account to `NeedsRelogin` / `"session_expired"`, run the relay for the account channel; the agent's event has `State == NeedsRelogin`, `StateReason == ""`, `LastConnectedAtUnixMs == 0`; the manager receives an event with `StateReason == "session_expired"`; assert the agent connection never receives an event whose `StateReason` is non-empty (collect every event until the manager's full event arrived).
- `ChannelAccountStatusChanged_AfterManagerLosesManage_TheReasonIsNoLongerDelivered` — downgrade through the mechanism found for the second Suspected finding; the next event to that connection has `StateReason == ""`.
- `ChannelAccountStatusChanged_OtherOrganizationAndNonReaders_ReceiveNothing`.
- `ListChannelAccounts_Agent_IsOkAndRedacted_OwnerSeesReasonAndCanManage` — replace the `ExpectForbiddenAsync<ListChannelAccounts>(agent, …)` assertion at `:752`. The plain member at `:710` stays Forbidden (`MutationResult`, `RequestOpCode == 0x4004`).
- `SendReply_WhileAccountNeedsRelogin_IsUnavailable_AndInternalNoteIsOk` — `PostMessageReply.Status == OpStatus.Unavailable` for `SendReply`; `OpStatus.Ok` for `AddInternalNote` in the same conversation.
- `StartZaloQrLogin_WithChannelAccountId_IsOk_AndForeignAccountIsNotFound` — typed `StartZaloQrLoginReply`; an agent still gets `MutationResult` Forbidden with `RequestOpCode == 0x4000`.
- `EventRelay_AccountMismatchResult_IsRelayedAsAccountMismatch_ToTheRequesterOnly` — command result `{"status":"account_mismatch",…}` produces `ZaloQrLoginUpdatedEvent.Status == ZaloQrLoginStatus.AccountMismatch` with empty `QrImagePngBase64`.

### 8. Client socket (`client/Nx.Socket`)

1. New `Omnichannel/ChannelAccountSnapshot.cs`: `public sealed record ChannelAccountSnapshot(Guid ChannelAccountId, ChannelKind Kind, string DisplayName, ChannelAccountState State, string StateReason, long LastConnectedAtUnixMs);`
2. New `Omnichannel/ListChannelAccountsOutcome.cs`: `public sealed record ListChannelAccountsOutcome(OpStatus Status, IReadOnlyList<ChannelAccountSnapshot> Accounts, bool CallerCanManage)` with `public bool IsOk => this.Status == OpStatus.Ok;`.
3. `IOmnichannelSocketClient`: add
   `Task<ListChannelAccountsOutcome> ListChannelAccountsAsync(CancellationToken ct = default);` and
   `IDisposable SubscribeChannelAccountStatusChanges(Action<ChannelAccountSnapshot> callback);`
4. `SocketSession.Omnichannel.cs`: implement both with `RequestPooledAsync<ListChannelAccounts, ListChannelAccountsReply, ListChannelAccountsOutcome>` and `Subscribe<ChannelAccountStatusChangedEvent>`; copy out of the pooled packet through `internal static ChannelAccountSnapshot[] CopyChannelAccounts(ChannelAccountWire[]? wire)` (null strings become `string.Empty`).
5. No client method for `StartZaloQrLogin` in this prompt (the login UI is the portal prompt).
6. New `tests/client/Nx.Socket.Tests/SocketSessionOmnichannelAccountTests.cs`, same style as `SocketSessionAdminTests.cs`: `ListChannelAccountsReply_MapsAccountsAndCallerCanManage`, `CopyChannelAccounts_Null_IsEmpty`, `ChannelAccountStatusChangedEvent_MapsEveryField`.

### 9. App session and UI model

1. `ConversationRoomItem.cs`: add `public Guid OmniChannelAccountId { get; init; }` and `public bool IsExternalSendUnavailable { get; init; }` (summary: "True when replies to the customer cannot be sent right now."). No reason and no state property.
2. New `ui/Nx.UI.Core/Models/ChannelAccountNoticeItem.cs`: `public sealed record ChannelAccountNoticeItem(Guid ChannelAccountId, string DisplayName);` — no state and no reason.
3. `IOmnichannelWorkspaceSession.cs`: add
   `event Action<IReadOnlyList<ChannelAccountNoticeItem>>? ChannelAccountNoticesChanged;` and
   `Task<IReadOnlyList<ChannelAccountNoticeItem>> LoadChannelAccountNoticesAsync(CancellationToken ct = default);`
   `ShowcaseWorkspaceSession.Omnichannel.cs` implements both (empty list, event never raised). Update the hand-written `SecondScopeSession` in `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs:464`.
4. `OmnichannelModelMapper.MapConversation`: add a parameter `bool sendUnavailable`; set `OmniChannelAccountId = s.ChannelAccountId` and `IsExternalSendUnavailable = sendUnavailable`.
5. `SocketWorkspaceSession` (`.cs` and `.Omnichannel.cs`):
   - state: `ConcurrentDictionary<Guid, (ChannelKind Kind, string DisplayName, ChannelAccountState State)> _channelAccounts` and `volatile bool _callerCanManageChannelAccounts`. Do **not** store `StateReason` or `LastConnectedAtUnixMs` in the Shell.
   - rule: a conversation is send-unavailable when its account is known and its state is not `ChannelAccountState.Active`. An unknown account counts as available (the server stays the guard).
   - `AppendOmnichannelRoomsAsync` (`:282-322`): before mapping the rooms, call `ListChannelAccountsAsync` in its own `try/catch`; on `IsOk` replace the map and the flag; on any other status or exception keep the previous map. A failed account list must never fail the room sync.
   - subscribe `_socket.SubscribeChannelAccountStatusChanges(this.OnChannelAccountPush)` next to the two subscriptions at `SocketWorkspaceSession.cs:71-72` and dispose it with them.
   - `OnChannelAccountPush`: update the map; for every room in `_omniRooms` with that `OmniChannelAccountId` whose `IsExternalSendUnavailable` changes: replace it (`with`), persist it (`PersistOmniRoomAsync`), raise `OmnichannelConversationChanged`; then raise `ChannelAccountNoticesChanged` with the recomputed list.
   - `OnOmniConversationPush` (`:550-579`): pass the computed flag to the mapper.
   - notices: when `_callerCanManageChannelAccounts`, every account with `Kind == ZaloPersonal && State == NeedsRelogin`, ordered by `DisplayName`; otherwise an empty list. `LoadChannelAccountNoticesAsync` returns that list without a network call. Raise `ChannelAccountNoticesChanged` after each successful `ListChannelAccountsAsync` too.
   - `SendOmnichannelMessageAsync` (`:405-449`): when `!isInternalNote && outcome.Status == OpStatus.Unavailable`, set `IsExternalSendUnavailable = true` on the room through `UpdateOmniRoomAsync` and raise `OmnichannelConversationChanged` with the updated room. The returned item stays `Failed` as today. Notes are never affected.

### 10. View model and views

1. `Strings.resx` (vi-VN) and `Strings.en.resx` — add exactly these keys:

   | Key | vi-VN | en-US |
   |:--|:--|:--|
   | `OmnichannelSendUnavailableText` | `Hiện không thể gửi tin nhắn trong hội thoại này.` | `Messages can't be sent in this conversation right now.` |
   | `ChannelAccountReloginNoticeFormat` | `Tài khoản Zalo “{0}” cần đăng nhập lại. Hãy đăng nhập lại trên trang quản trị.` | `Zalo account “{0}” needs to be signed in again. Sign in again on the admin portal.` |
   | `ChannelAccountReloginNoticeManyFormat` | `{0} tài khoản Zalo cần đăng nhập lại. Hãy đăng nhập lại trên trang quản trị.` | `{0} Zalo accounts need to be signed in again. Sign in again on the admin portal.` |

2. `WorkspaceViewModel`:
   - `[ObservableProperty] public partial bool IsExternalSendUnavailable { get; set; }` set from the room where `IsOverseeReadOnly` is set (`WorkspaceViewModel.cs:881`) and in `OnSessionOmnichannelConversationChanged` when `room.RoomId == this.ActiveRoomId` (`WorkspaceViewModel.Omnichannel.cs:484-500`).
   - `public bool IsSendBlocked => this.IsOmnichannelRoom && this.IsExternalSendUnavailable && !this.IsInternalNoteMode;`
   - `public bool IsComposerInputEnabled => !this.IsSendBlocked;`
   - `public string SendUnavailableText => _loc.Get("OmnichannelSendUnavailableText");`
   - `CanSendMessage` (`:614-615`) becomes `this.IsComposerVisible && !this.IsSendBlocked && (…existing…)`.
   - raise `PropertyChanged` for `IsSendBlocked`, `IsComposerInputEnabled` and `CanSendMessage` whenever `IsExternalSendUnavailable`, `IsOmnichannelRoom` or `ActiveComposerMode` changes (`[NotifyPropertyChangedFor]` on those three properties).
   - `SendPlainMessageDirectAsync` (`WorkspaceViewModel.Composer.cs:474-487`) returns at once when `IsSendBlocked`.
   - notices: subscribe to `ChannelAccountNoticesChanged` where `OmnichannelConversationChanged` is subscribed (`WorkspaceViewModel.cs:98`, unsubscribe at `:995`), marshal through `_dispatcher.Post`; call `LoadChannelAccountNoticesAsync(ct)` right after `LoadOmnichannelLabelsAsync(ct)` (`:798`). Expose `public bool HasChannelAccountNotice` and `public string ChannelAccountNoticeText`: empty for no item; `_loc.Format("ChannelAccountReloginNoticeFormat", name)` for one; `_loc.Format("ChannelAccountReloginNoticeManyFormat", count)` for more.
3. `ConversationTimelineView.axaml`:
   - a one-line banner directly above the composer input `Border` (`:1807-1808`): `IsVisible="{Binding IsSendBlocked}"`, `TextBlock Text="{Binding SendUnavailableText}"`, `TextWrapping="Wrap"`, same brushes as the Oversee banner (`:287-300`);
   - bind the composer text input's `IsEnabled` to `IsComposerInputEnabled`;
   - the reply/note mode toggle (`:1210`, `:1231`) stays enabled so the agent can switch to note mode and write a note.
4. `ConversationListView.axaml`: a banner at the top of the list, `IsVisible` = `HasChannelAccountNotice` **and** `IsOmnichannelSection` (`WorkspaceViewModel.cs:530`; use a `MultiBinding` with `BoolConverters.And`), text `ChannelAccountNoticeText`, wrapping, not dismissable.
5. No state name, reason code or account id is shown anywhere in the app.

### 11. Client tests (`tests/app/Nx.UI.Tests`)

`SocketWorkspaceOmnichannelTests.cs` (NSubstitute `ISocketSession`, as today):

- `LoadRooms_AccountNeedsRelogin_MarksItsConversationsSendUnavailable_AndOthersAvailable` (two accounts, two conversations).
- `LoadRooms_AccountListFails_RoomsStillLoad_AndAreSendAvailable`.
- `ChannelAccountPush_ToNeedsRelogin_RaisesConversationChangedWithSendUnavailable`, and `…_BackToActive_ClearsIt`.
- `SendReply_Unavailable_MarksRoomSendUnavailable`; `AddInternalNote_WhileSendUnavailable_IsSentAndStaysOk`.
- `Notices_CallerCannotManage_AreAlwaysEmpty`; `Notices_CallerCanManage_ListZaloAccountsInNeedsRelogin`.
- `NoReasonReachesUiModels` — list reply and push both carry `StateReason = "session_expired"`; serialize every `ConversationRoomItem` and `ChannelAccountNoticeItem` the session produced with `LocalStoreJsonContext` / `ToString()` and assert none contains `session_expired` or `NeedsRelogin`.

`WorkspaceViewModelTests.cs` (or a new `OmnichannelSendGuardViewModelTests.cs`):

- `ActiveRoomSendUnavailable_ReplyMode_BlocksSend_AndShowsTheNeutralLine` — `IsSendBlocked`, `!CanSendMessage` with text typed, `!IsComposerInputEnabled`, `SendUnavailableText == "Hiện không thể gửi tin nhắn trong hội thoại này."` under vi-VN; `SendMessageCommand` does not call `SendMessageAsync`.
- `ActiveRoomSendUnavailable_NoteMode_AllowsTheNote` — after `SetInternalNoteModeCommand`: `!IsSendBlocked`, `CanSendMessage`, the send calls `SendMessageAsync(…, isInternalNote: true, …)`.
- `ConversationChanged_ForActiveRoom_TogglesSendBlockedLive`.
- `SendUnavailableText_ContainsNoStateOrReason` — for both cultures the text contains none of `relogin`, `NeedsRelogin`, `session`, `đăng nhập`, `Zalo`.
- `ChannelAccountNotice_OneAndMany_UseTheTwoFormats`; `ChannelAccountNotice_None_IsHidden`.
- `InternalChatRoom_IsNeverSendBlocked`.

`LocalizationResxTests` must stay green (both resx files carry the same keys).

### 12. Skill note

`.agents/skills/omnichannel/reference/zalo-personal.md`: add a short "Re-login" section: targeted (`StartZaloQrLogin.ChannelAccountId`) and uid-resolved re-login restore the same account row; a different uid ends `AccountMismatch` and changes nothing; a self-terminated runtime is removed and its lease released; pending jobs of a `NeedsRelogin` / `Disabled` account are failed by the sweep; agents get no reason.

## Constraints

- Load and follow `do-not-do`, `omnichannel`, `nalix-core`, `identity-and-deployment`, `csharp-aot`, `avalonia-client`, `testing`, `review-gates`.
- **Tenancy:** every SQL statement carries `organization_id` and runs through the store's organization session so forced RLS applies; the uid lookup is scoped by organization and has a cross-organization test (`identity-and-deployment`, `testing`).
- **Privacy:** no message text, contact or account display name, phone number, Zalo uid, cookie or QR image in logs, `NOTIFY` payloads or push payloads. Logs carry ids, states and machine reason codes only. `[LoggerMessage]` source-generated logging only (`csharp-aot`, `do-not-do`).
- **No push in this prompt.** If one is ever added, its payload has ids and counts only.
- **Crypto:** `server/` must not reference `System.Security.Cryptography`.
- **Permissions:** a denied `[RequirePermission]` answers with the common `MutationResult` (`0x7F00`, `RequestOpCode` set). Typed outcomes that depend on data (`NotFound` for the targeted account, redaction, `CallerCanManage`) are decided in the service and returned in the typed reply. Never trust an organization, member or permission sent by the client.
- **Wire:** only the three additive changes of the Design table. Never reorder, renumber, retype or remove a field; never reuse an opcode; the golden manifest changes only by appending to those two lines. `WireProtocol.Version` stays `1`.
- **No speculative contracts:** every added field and enum value has its handler or producer and its tests in this prompt. Do not add a client `StartZaloQrLogin` method, a portal page, or any packet "for later".
- **Naming:** never prefix a C# type with `Nx`. Do not add any new type whose name starts with `Omni` (existing `Omni*` types keep their names; new types here are `ChannelAccountSnapshot`, `ListChannelAccountsOutcome`, `ChannelAccountNoticeItem`).
- **C# 14 / Native AOT:** 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members, no reflection serializers, `TimeProvider` for time, `Guid.CreateVersion7()` for ids, 0 warnings.
- **Tests:** never skip, disable or delete a test to get green. No wall-clock sleeps, no fixed ports, no real Zalo; use substitutes, `FakeTimeProvider`, and signals with bounded timeouts.
- **Plausible wrong fixes — do not do these:**
  - Sending the full `ChannelAccountWire` to the `omni:` group and "hiding the reason in the client". The reason must never reach a non-manager connection.
  - Adding the account state or a reason string to `ConversationRoomItem`, a view model, or a resx text. The UI gets one boolean and one neutral sentence.
  - Blocking internal notes when the account is not `Active`.
  - Letting the client pick the sending account, or adding a channel account id to `SendReply`.
  - Fixing the unique-index failure with `ON CONFLICT … DO UPDATE` on the uid index so a scan silently rebinds a row, or accepting a different uid on a targeted re-login. A different uid is `AccountMismatch` and changes nothing.
  - Creating a second account row for a uid that already has one in the organization (conversations would detach).
  - Removing the dead runtime from the registry without the drain of Task 6.6 (jobs would stay pending forever), or draining jobs of an account whose state is `Active`, `Degraded` or `Connecting`.
  - Adding per-account visibility or changing `SystemRoleCatalog` (both are owner decisions against).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A connection with `omnichannel.conversation.read` but without `omnichannel.channel_account.manage` never receives a `ChannelAccountWire` with a non-empty `StateReason` or a non-zero `LastConnectedAtUnixMs`, in `ChannelAccountStatusChangedEvent` (`0x4801`) or in `ListChannelAccountsReply` (`0x4005`); a manager connection receives `StateReason == "session_expired"` for the same change.
- [ ] `ListChannelAccounts` (`0x4004`) returns `OpStatus.Ok` with `CallerCanManage == false` for an agent and `true` for an Owner; a member without `omnichannel.conversation.read` gets `MutationResult` with `OpStatus.Forbidden` and `RequestOpCode == 0x4004`.
- [ ] `SendReply` (`0x4014`) to a conversation whose account is `Connecting`, `Degraded`, `NeedsRelogin` or `Disabled` returns `PostMessageReply.Status == OpStatus.Unavailable` and creates no outbound job; `AddInternalNote` (`0x4016`) in the same conversation returns `OpStatus.Ok`.
- [ ] In the app, an omnichannel conversation whose account is not `Active` shows exactly "Hiện không thể gửi tin nhắn trong hội thoại này." (vi-VN) / "Messages can't be sent in this conversation right now." (en-US) above a disabled reply input; `CanSendMessage == false` in reply mode and `true` in note mode; a racing send that returns `Unavailable` produces the same state.
- [ ] No `ConversationRoomItem`, `ChannelAccountNoticeItem` or view-model string contains a state name or reason code (`NoReasonReachesUiModels`, `SendUnavailableText_ContainsNoStateOrReason` pass).
- [ ] A manager sees the re-login notice for each Zalo account in `NeedsRelogin` after sign-in (from `ListChannelAccounts`) and live (from `0x4801`); a non-manager never sees it.
- [ ] `StartZaloQrLogin` (`0x4000`) with a `ChannelAccountId` of the caller's organization queues a command targeting that account; an unknown, foreign or non-Zalo id returns `StartZaloQrLoginReply.Status == OpStatus.NotFound` and queues nothing.
- [ ] Re-login (targeted, or untargeted scan of an existing uid) keeps the account id, keeps every conversation attached, leaves exactly one row per uid per organization, and never ends `internal_error`; a different uid ends `ZaloQrLoginStatus.AccountMismatch` (`9`) with material, uid and state unchanged.
- [ ] A runtime that ends itself is removed from `ZaloRuntimeRegistry`, its uid lease is released exactly once, and a later `StartAsync` succeeds; pending jobs of an unmanaged `NeedsRelogin` / `Disabled` account are failed `account_not_active` by the sweep.
- [ ] A job of account A is never passed to a send call with account B's session, whether A is `NeedsRelogin` or `Active` without a session (the three `JobOfAccountA_…` tests and the two store tests pass).
- [ ] `wire-manifest.v1.txt` differs from `master` only by the two appended fields; `WireProtocol.Version == 1`.
- [ ] Every test named in Tasks 1, 2, 5, 6, 7, 8 and 11 exists and passes; no test was skipped or removed.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64
git diff origin/master -- tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt   # exactly two changed lines
```

## Out of scope

- The web portal (`wasm/**`): the Zalo account page, the QR login screen and any portal notice are a later prompt. Nothing under `wasm/` is edited here.
- Push notifications (FCM/APNs/WNS) for account health.
- Per-account visibility or per-account agent lists; any change to `SystemRoleCatalog` or role defaults.
- A QR login screen or a `StartZaloQrLogin` call in the Avalonia app.
- Facebook Messenger account health (`Nx.Connector.Messenger`); the manager notice covers Zalo personal accounts only.
- SQL migrations, new opcodes, a `WireProtocol.Version` bump.
- Automatic re-queue of jobs that failed while the account was logged out; the agent sends again.
- Resolving the `nalix-core` versus `review-gates` wording on appended fields (needs its own docs prompt).
