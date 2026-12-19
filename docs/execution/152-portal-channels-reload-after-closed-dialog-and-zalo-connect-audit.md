# 152 — Reload /channels after a mutation that finished behind a closed dialog; audit Zalo connect, disconnect and relogin and Facebook token update

> **Coordinator decisions (binding):**
> - Add `AuditAction` 21 (`ChannelAccountRelogin`) and 22 (`ChannelAccountTokenUpdated`). This is additive in the dev phase: update the golden manifest in this PR and keep `WireProtocol.Version` at 1.
> - Audit Zalo actions in the connector on the real outcome. Audit detail carries ids only.
> - Never rebase. Wherever this prompt says rebase, run `git fetch origin master && git merge origin/master` instead.
> - Prompt 151 may run in parallel and may touch `InMemoryOmnichannelStore.cs`, the resx files or the manifest. Resolve conflicts by keeping both sides.


> **Type:** fix
> **Scope:** `wasm/channels` (portal view models) + `server/omnichannel-audit` (Zalo connector audit, Facebook token-update audit)
> **Depends on:** none (149 and 140 are merged on `origin/master`). Runs in parallel with 150 (`app/Nx.Socket`) and 151 (`satellites/Nx.Connector.Messenger` + omnichannel inbound retention); this prompt touches none of their files.
> **Declared paths:**
> - `wasm/Nx.Web.ViewModels/Screens/FacebookPageConnectFlow.cs`
> - `wasm/Nx.Web.ViewModels/Screens/ZaloLoginFlow.cs`
> - `wasm/Nx.Web.ViewModels/Screens/AuditText.cs`
> - `wasm/Nx.Web/Resources/Strings.resx`
> - `wasm/Nx.Web/Resources/Strings.en.resx`
> - `tests/wasm/Nx.Web.Tests/FacebookPageConnectFlowTests.cs`
> - `tests/wasm/Nx.Web.Tests/ZaloLoginFlowTests.cs`
> - `tests/wasm/Nx.Web.Tests/ChannelManagerAssetsTests.cs`
> - `contracts/Nx.Contracts.Identity/AuditAction.cs`
> - `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/FacebookPageContractTests.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IChannelAccountStore.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IChannelAccountAuditStore.cs` (new)
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresChannelAccountStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresChannelAccountAuditStore.cs` (new)
> - `server/Nx.Application/Omnichannel/Accounts/FacebookPageAccountService.cs`
> - `satellites/Nx.Connector.Zalo/Commands/ZaloCommandProcessor.cs`
> - `satellites/Nx.Connector.Zalo/Program.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/server/Nx.Application.Tests/FacebookPageAccountServiceTests.cs`
> - `tests/server/Nx.Application.Tests/FacebookPageStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/ChannelAccountAuditStoreIntegrationTests.cs` (new)
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloCommandProcessorTests.cs`

## Context

Part A. The portal `/channels` list is refreshed by `ChannelAccountStatusChangedEvent` plus a 60 s poll, and a manager without `omnichannel.conversation.read` never receives the event (`.agents/skills/admin-portal/SKILL.md`). So every mutation must reload the list itself. `FacebookPageConnectFlow.SubmitAsync` skips that reload when the dialog was closed while the request ran, so a successful connect or token update leaves `/channels` stale for up to 60 s. The Zalo QR flow has the same gap in a different shape.

Part B. The org audit log (`audit_log`, written through `AuditLogWriter`, read by `/audit`) already records Facebook Page connect/disconnect (`AuditAction` 19/20, prompt 140) and manager changes (17/18). It does **not** record anything for Zalo accounts, because Zalo connect, relogin and disconnect run inside the isolated `Nx.Connector.Zalo` process, not in `Nx.Host`. The portal also has no sentence for actions 19/20 yet (they render as "unknown action"; prompt 140 deferred this). This prompt closes both gaps. No packet, opcode or handler is added or changed.

## Findings

- Verified: `SubmitAsync` returns early without reloading when the phase is no longer `Sending` (dialog closed, or `OnConnectionReplaced` moved it to `Editing`), even for `OpStatus.Ok` — `wasm/Nx.Web.ViewModels/Screens/FacebookPageConnectFlow.cs:178-182`. The reload only runs on the in-dialog path — `:184-189`.
- Verified: the other `/channels` mutations always reload: `ChannelAccountsScreen.MutateAsync` calls `LoadCoreAsync(..., explicitLoad: true)` after every disconnect/reconnect/manager command whatever the status — `wasm/Nx.Web.ViewModels/Screens/ChannelAccountsScreen.cs:227-269`. They are not affected.
- Verified: `ZaloLoginFlow.CloseAsync` bumps `_generation`, resets and sets `Closed`, then sends `CancelZaloQrLogin` — `ZaloLoginFlow.cs:170-185`. `Apply` ignores every event unless the phase is `Starting|Pending|Scanned` — `:314-317`; the only reload is on `ZaloQrLoginStatus.Connected` inside `Apply` — `:344-345`. So when the user closes the dialog after scanning, the connector can still finish the login (the cancel is only queued), and the `Connected` event is dropped: no reload. The same holds for the "closed or replaced while the reply was in flight" path — `:258-266`, which cancels and returns without a reload.
- Verified: Facebook connect and disconnect already audit in the same tenant transaction as the change — `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresChannelAccountStore.cs:375` (`ChannelAccountConnected`), `:413` (`ChannelAccountDisconnected`), helper `WriteAccountAuditAsync` `:420-438` with `detailJson = {"channelAccountId":"<guid>"}`, `targetKind = ChannelAccount`. The store always writes action 19, including when `existing` is an already-connected Page whose token is replaced (`FacebookPageAccountService.cs:~145-160` builds the record, `existing` is known there).
- Verified: Zalo disconnect, QR login and relogin are only queued by the server (`ChannelAccountService.cs:62-100`, `:172-236`, no audit) and executed by the connector: `ZaloCommandProcessor.cs:381-399` (`DisconnectAsync`), connect/relogin at `:300-370` (`relogin = existing is not null` at `:322`; `SaveSessionMaterialAsync` + `SetChannelAccountStateAsync` + `_runtimes.StartAsync`). The command row carries the actor in `command.RequestedByMemberId`. The connector references `Nx.Infrastructure` (`Nx.Connector.Zalo.csproj`) and builds `PostgresChannelAccountStore` in `satellites/Nx.Connector.Zalo/Program.cs:77`, so it can call a store directly. No audit call exists anywhere in `satellites/` today.
- Verified: `AuditLogWriter` is `internal` to `Nx.Infrastructure` — `server/Nx.Infrastructure/Persistence/Identity/AuditLogWriter.cs:15`. The connector must therefore go through a public store, not the writer.
- Verified: the omnichannel ports are held to a small method count by architecture tests (`tests/architecture/Nx.Architecture.Tests/OmnichannelApplicationStructureTests.cs:94,142`, and `IChannelAccountStore` has already been split once — `IChannelAccountStore.cs:67-69`). Do not add methods to `IChannelAccountStore`; use a new one-method port.
- Verified: `AuditAction` today ends at `ChannelAccountDisconnected = 20` — `contracts/Nx.Contracts.Identity/AuditAction.cs:63`; the golden line is `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt:44`; the number test is `tests/contracts/Nx.Contracts.Tests/FacebookPageContractTests.cs:38-41`. `AuditText.KnownActions` ends at 18, and `Audit_Name_19/20`, `Audit_Sentence_19/20` do not exist in either resx (prompt 140 `:233` deferred them).
- Verified: the portal shows only a fixed set of `AuditDetail` keys and hides `channelAccountId` (`admin-portal` skill, `/audit` row), so the `{"channelAccountId":...}` detail needs no new portal handling.
- Suspected: a `CancelZaloQrLogin` reload sent right after the cancel reply can still run before the connector has stored the account, so the reload may be early. Confirm in the test (the fake client answers instantly); accept it as best effort, the 60 s poll and `ChannelAccountStatusChangedEvent` remain the backstop. Do not add a timer.

## Tasks

### A. Portal reload

1. `FacebookPageConnectFlow.SubmitAsync` (`FacebookPageConnectFlow.cs:178-189`): restructure the post-request code so that on `status == OpStatus.Ok` the flow **always** awaits `_reload()` and returns `true`, whatever the phase. Phase handling stays: only when `this.Phase == FacebookPagePhase.Sending` set `Done` and `Raise()` (before the reload, as today); when the phase is no longer `Sending` do not touch phase, `ErrorKey` or fields. A non-`Ok` status keeps the current behaviour (phase `Sending` → `Fail(KeyFor(status))`; otherwise return `false` without a reload and without reopening the dialog). Keep the file free of storage, logging and JS interop and never keep the token. Wrap the reload so a transport exception from it cannot turn a successful submit into a thrown exception: `try { await _reload() } catch (Exception ex) when (ScreenErrors.IsTransport(ex) || ex is OperationCanceledException) { }` with a one-line comment (the next poll retries), mirroring `ZaloLoginFlow.ReloadAsync` (`ZaloLoginFlow.cs:374-385`).
2. `ZaloLoginFlow`: add one reload after a cancel that may have raced with a finishing login. In `CloseAsync` (`:170-185`) after `await this.CancelQuietlyAsync(toCancel)`, `await this.ReloadAsync().ConfigureAwait(false)`. In `StartCoreAsync` at the `generation != _generation` branch (`:258-266`) after `await this.CancelQuietlyAsync(outcome.LoginId)`, do the same. Only when a cancel was actually sent (not when `toCancel == Guid.Empty`). `ReloadAsync` already swallows transport and cancellation exceptions. Do **not** re-subscribe to events after close and do not change `Apply`'s phase guard: QR image and phase rules stay as they are.
3. Tests (xUnit + NSubstitute, same helpers as the neighbours; no bUnit), in `tests/wasm/Nx.Web.Tests/FacebookPageConnectFlowTests.cs`:
   - `Submit_OkAfterDialogClosedWhileSending_ReloadsOnceAndReturnsTrue`: a `TaskCompletionSource<OpStatus>` makes `ConnectFacebookPageAsync` pending, call `SubmitAsync`, call `flow.Close()`, complete with `Ok`; assert the result is `true`, `reloads[0] == 1`, `flow.Phase == FacebookPagePhase.Closed`.
   - `Submit_OkAfterConnectionReplacedWhileSending_ReloadsOnce`: same but `flow.OnConnectionReplaced()` instead of `Close()`; assert `reloads[0] == 1` and `flow.Phase == FacebookPagePhase.Editing` (state untouched).
   - `Submit_FailureAfterDialogClosed_DoesNotReloadOrReopen`: complete with `OpStatus.Conflict` after `Close()`; assert `false`, `reloads[0] == 0`, `Phase == Closed`.
   - `Submit_OkReloadThrowsTransport_StillReturnsTrue`: reload delegate throws a transport exception (use the same exception type the existing `Submit_TransportException_*` test uses); assert `true`.
   In `tests/wasm/Nx.Web.Tests/ZaloLoginFlowTests.cs`:
   - `CloseAsync_WhileScanned_CancelsThenReloadsOnce` and `CloseAsync_BeforeAnyLogin_DoesNotReload` (the second asserts no cancel and no reload when `LoginId == Guid.Empty`).
   - `StartReplyAfterClose_Ok_CancelsThenReloadsOnce`: hold `StartZaloQrLoginAsync` pending, close, complete with an Ok outcome; assert `CancelZaloQrLoginAsync(loginId)` received once and the reload callback ran once.

### B. Audit

4. Contract: in `contracts/Nx.Contracts.Identity/AuditAction.cs` append, with `<summary>` docs, `ChannelAccountRelogin = 21` ("An administrator re-logged a Zalo account in, replacing its session") and `ChannelAccountTokenUpdated = 22` ("An administrator replaced the access token of a connected Facebook Page account"). Do not change 17-20. Update the `AuditAction` line of `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt` (`:44`) with `| ChannelAccountRelogin=21 | ChannelAccountTokenUpdated=22` in the same order/format as the neighbours, and extend `FacebookPageContractTests.cs` with `AuditAction_ReloginAndTokenUpdated_AreTwentyOneAndTwentyTwo`. This is an additive enum value in the development phase: golden updated in this PR, no `WireProtocol.Version` bump, no packet change (`review-gates` protocol table). Do not add a field to `AuditEntryWire`.
5. New port `server/Nx.Abstractions/Persistence/Omnichannel/IChannelAccountAuditStore.cs` (one method, file-scoped namespace `Nx.Abstractions.Persistence.Omnichannel`, 2-line PPN header, XML docs):
   `Task RecordChannelAccountEventAsync(OrganizationId organizationId, MemberId? actorMemberId, AuditAction action, Guid channelAccountId, DateTimeOffset nowUtc, CancellationToken ct = default);`
   Doc: "Appends one audit row for a channel account lifecycle event in its own tenant transaction. Never carries secrets, phone numbers or provider ids."
6. Implement it in new `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresChannelAccountAuditStore.cs` (`public sealed class PostgresChannelAccountAuditStore(NpgsqlDataSource)` written as the other stores do, null-check, no primary-constructor if the neighbours do not use one): `OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct)`, `AuditLogEntry.Create(organizationId, actorMemberId, action, nowUtc, detailJson: "{\"channelAccountId\":\"<D guid>\"}", targetKind: AuditTargetKind.ChannelAccount, targetId: channelAccountId)`, `AuditLogWriter.InsertAuditLogAsync(session, organizationId, entry, ct)`, `session.CommitAsync(ct)`. Reject (throw `ArgumentOutOfRangeException`) any `action` other than 19, 20, 21, 22 so the port cannot be used for arbitrary audit writes. Org-scoped: the session sets the tenant, `IdentitySql.InsertAuditLog` already takes `organization_id`; no new SQL.
7. Facebook token update. In `IChannelAccountStore.cs` change `IFacebookPageAccountStore.ConnectFacebookPageAsync` to take a new parameter `bool replacesExistingToken` (after `encryptedToken`, before `actorMemberId`); update its XML doc. In `PostgresFacebookPageAccountStore.ConnectFacebookPageAsync` (`PostgresChannelAccountStore.cs:375`) write `AuditAction.ChannelAccountTokenUpdated` when it is true and `AuditAction.ChannelAccountConnected` otherwise. In `FacebookPageAccountService.cs` pass `existing is not null` (the variable is already computed above the call). Update the in-memory double `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:~330` to record the same action, and update all call sites in `tests/server/Nx.Application.Tests/FacebookPageAccountServiceTests.cs` and `FacebookPageStoreIntegrationTests.cs` (existing assertions that expect `ChannelAccountConnected` for a first connect stay; add the new cases below).
8. Zalo connector. In `satellites/Nx.Connector.Zalo/Commands/ZaloCommandProcessor.cs` add a trailing optional constructor parameter `IChannelAccountAuditStore? audit = null` (after the existing trailing parameters, so `ZaloMessageActionTests.cs:236` and the other constructors keep compiling) and a private helper `AuditAsync(ConnectorCommandRecord command, AuditAction action, Guid accountId, CancellationToken ct)` that: returns when `_audit is null`; calls `RecordChannelAccountEventAsync(command.OrganizationId, command.RequestedByMemberId, action, accountId, _time.GetUtcNow(), ct)`; catches every exception except `OperationCanceledException` and logs a warning through the existing logger infrastructure of that project (add a `LoggerMessage` entry in the project's existing logging class, carrying only `OrganizationId`, `ChannelAccountId`, action number; never the exception message of a Zalo call and never material, uid or phone). A failed audit write must not fail or retry the command. Call it:
   - connect/relogin: after `SaveSessionMaterialAsync` and `SetChannelAccountStateAsync(... Connecting ...)` (`:~346-348`) and before `_runtimes.StartAsync`, with `ChannelAccountRelogin` when `relogin` is true and `ChannelAccountConnected` when false;
   - disconnect: after `SetChannelAccountStateAsync(... Disabled, "disconnected" ...)` (`:397`), with `ChannelAccountDisconnected`.
   Do not audit the refused cases (`account_mismatch`, `account_not_found`, `account_required`), cancelled or expired logins, `ReconnectAccount` or `Typing`/`Seen`. The detail JSON is only `channelAccountId`: no uid, no display name, no phone, no session material.
   In `satellites/Nx.Connector.Zalo/Program.cs` build `PostgresChannelAccountAuditStore audit = new(dataSource);` beside `accounts` (`:77`) and pass it as the last argument of `new ZaloCommandProcessor(...)` (`:~100`). Do not touch `ZaloConnectorSupervisor`, `ZaloAccountRuntime` or any `Nx.Connector.Messenger` file.
9. Portal strings. In `AuditText.KnownActions` append `ChannelAccountConnected`, `ChannelAccountDisconnected`, `ChannelAccountRelogin`, `ChannelAccountTokenUpdated`. In **both** resx files add `Audit_Name_19..22` and `Audit_Sentence_19..22` next to `Audit_Name_17/18` (`Strings.resx:302-305`, `Strings.en.resx:302-305`), same `{0}` convention (target name in `<strong>`, as 17/18). Vietnamese (default): 19 "Đã kết nối tài khoản kênh" / "đã kết nối một tài khoản kênh"; 20 "Đã ngắt kết nối tài khoản kênh" / "đã ngắt kết nối một tài khoản kênh"; 21 "Đã đăng nhập lại tài khoản Zalo" / "đã đăng nhập lại một tài khoản Zalo"; 22 "Đã thay token của trang Facebook" / "đã thay token của một trang Facebook". English: "Channel account connected" / "connected a channel account"; "Channel account disconnected" / "disconnected a channel account"; "Zalo account logged in again" / "logged a Zalo account in again"; "Facebook Page token replaced" / "replaced the token of a Facebook Page". Mention no token, phone or id. Extend `tests/wasm/Nx.Web.Tests/ChannelManagerAssetsTests.cs` (the resource-key list at `:32` and the `AuditText` test at `:123-128`) with the four new actions; `LocalizationParityTests` must still pass.
10. Server and satellite tests:
    - `tests/server/Nx.Application.Tests/FacebookPageAccountServiceTests.cs`: `Connect_ExistingPage_AuditsTokenUpdated` (second submit for the same Page id, or with the row id, records `ChannelAccountTokenUpdated` once) and `Connect_NewPage_AuditsConnected`.
    - `tests/server/Nx.Application.Tests/FacebookPageStoreIntegrationTests.cs`: `ConnectWithReplacesExistingToken_WritesTokenUpdatedAudit`.
    - New `tests/server/Nx.Application.Tests/ChannelAccountAuditStoreIntegrationTests.cs` (same Testcontainers fixture as the Facebook store integration tests): `Record_WritesRowWithActorTargetAndOnlyChannelAccountIdDetail`; `Record_RowIsInvisibleToAnotherOrganization` (read under org B returns zero rows, row exists under org A); `Record_UnsupportedAction_Throws` (e.g. `AuditAction.PasswordChanged`).
    - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloCommandProcessorTests.cs`: use a recording fake of `IChannelAccountAuditStore` and assert `DisconnectAccount` → one `ChannelAccountDisconnected` with `RequestedByMemberId` as actor and the account id; a first QR login of a new uid → one `ChannelAccountConnected`; a QR login of an existing uid or with `ChannelAccountId` set → one `ChannelAccountRelogin`; `account_mismatch` and `account_not_found` → no audit; a throwing audit store → the command still ends `Succeeded`; the serialized detail JSON of every recorded call contains no uid, display name or the session blob.

## Constraints

- **Native AOT, org isolation, hand-written Npgsql** (`csharp-aot`, `identity-and-deployment`, `do-not-do`): no reflection, no EF, every audit row goes through `OrganizationDbSession` (tenant-set, forced RLS) with `organization_id`; the new store takes `OrganizationId` first. Reuse `IdentitySql.InsertAuditLog` through `AuditLogWriter`; no new SQL text.
- **Privacy**: audit detail is `{"channelAccountId": "<guid>"}` only. Never a Page access token, Zalo session material, `ExternalAccountUid` (Facebook PSID/Page id, Zalo uid), phone number or display name, in the row, in logs or in test output (`omnichannel`, `do-not-do`).
- **Code style**: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members, `_camelCase` fields only as the surrounding files already do, no `Nx`/`Nalix` type prefixes; no `System.Security.Cryptography` in `server/` (`csharp-aot`).
- **Portal rules** (`admin-portal`): `FacebookPageConnectFlow` must never use storage, logging or JS interop; the token stays write-only; `wasm/` may not reference `ui/`, `app/` or `server/`. No portal audit view or filter is added beyond the dropdown and sentence strings; no wire change.
- **Plausible wrong fixes**: (a) fixing only the Facebook flow and calling the Zalo flow "fine" because the event normally arrives; it is dropped after close (`ZaloLoginFlow.cs:314`). (b) Auditing Zalo in `ChannelAccountService` at request time: `Ok` only means queued, the QR connect has no account id yet, and a refused or failed command would leave a false "disconnected" row. Audit the real outcome in the connector. (c) Adding methods to `IChannelAccountStore` (architecture method-count test) or exposing `AuditLogWriter` as `public`. (d) Putting the Facebook "token update" in the detail JSON instead of its own action (the portal would show the same sentence for both). (e) Making the audit write failure fail the Zalo command or be silently swallowed without a log line.
- **Parallel work**: prompt 150 owns `app/Nx.Socket/**`; prompt 151 owns `satellites/Nx.Connector.Messenger/**`, `tests/satellites/Nx.Connector.Messenger.Tests/**` and the omnichannel inbound-retention code and its tests. Edit none of them. Shared files here with a small collision window: `wasm/Nx.Web/Resources/Strings*.resx` and `AuditAction.cs`/the wire manifest (re-run `git fetch origin master` and rebase before the final push; if either file changed upstream, keep both sides and re-run the parity and manifest tests), and `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresChannelAccountStore.cs` (151 may touch an adjacent omnichannel store, not this file).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `FacebookPageConnectFlowTests.Submit_OkAfterDialogClosedWhileSending_ReloadsOnceAndReturnsTrue` passes: after `Close()` during the request and an `Ok` reply, `SubmitAsync` returns `true`, the reload delegate ran exactly once, `Phase == Closed`.
- [ ] `Submit_FailureAfterDialogClosed_DoesNotReloadOrReopen` passes: `OpStatus.Conflict` after close gives `false`, zero reloads, `Phase == Closed`.
- [ ] `ZaloLoginFlowTests.CloseAsync_WhileScanned_CancelsThenReloadsOnce` and `StartReplyAfterClose_Ok_CancelsThenReloadsOnce` pass; `CloseAsync_BeforeAnyLogin_DoesNotReload` passes (no cancel, no reload).
- [ ] After a Zalo `DisconnectAccount` command the connector writes one `audit_log` row with `action = 20`, `actor_member_id = command.RequestedByMemberId`, `target_kind = ChannelAccount (4)`, `target_id = <account id>`, `organization_id = <org>`, `created_at` set, and `detail = {"channelAccountId":"<guid>"}` (`ZaloCommandProcessorTests`).
- [ ] A QR login that creates a new Zalo row writes action 19; one that restores an existing row (by `ChannelAccountId` or by matching uid) writes action 21; `account_mismatch`/`account_not_found` write none; a throwing audit store does not change the command result from `Succeeded`.
- [ ] A Facebook connect for an existing Page writes action 22, a first connect writes 19, disconnect keeps writing 20 (`FacebookPageStoreIntegrationTests`, `FacebookPageAccountServiceTests`).
- [ ] `ChannelAccountAuditStoreIntegrationTests.Record_RowIsInvisibleToAnotherOrganization` passes; `Record_UnsupportedAction_Throws` throws `ArgumentOutOfRangeException`.
- [ ] No test or code path puts a token, uid, phone number or display name into the audit `detail` (asserted in `Record_WritesRowWithActorTargetAndOnlyChannelAccountIdDetail` and the Zalo processor test).
- [ ] `AuditAction_ReloginAndTokenUpdated_AreTwentyOneAndTwentyTwo` and the golden manifest test pass; `ChannelManagerAssetsTests` and `LocalizationParityTests` pass with `Audit_Name_19..22` and `Audit_Sentence_19..22` in both resx files.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, and target .csproj files directly:
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# AOT proof of the connector (it gained a code path and a store):
dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64
```

## Out of scope

- A portal audit view, new filters or any packet/opcode/`AuditEntryWire` change; showing the account name in audit rows.
- Auditing Zalo `ReconnectAccount`, QR cancel, runtime `NeedsRelogin` transitions, the manager change (already audited), Facebook state changes made by the Messenger connector.
- A server-side request-time audit of queued commands; moving Zalo connect/disconnect into `Nx.Host`.
- Making connector audit writes atomic with the account state change (they follow it in their own transaction; a failed write is logged, not retried).
- Any change under `app/Nx.Socket`, `satellites/Nx.Connector.Messenger` or the omnichannel inbound retention code (prompts 150 and 151), the 60 s poll, `ChannelAccountsScreen`, and the QR rendering rules.
