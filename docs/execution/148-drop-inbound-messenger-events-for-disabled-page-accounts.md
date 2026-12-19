# 148 — Drop inbound Messenger events whose Facebook Page channel account is Disabled

> **Coordinator decisions (2026-12-19):**
> - Drop only `Disabled`, as written. Customer messages for `NeedsRelogin` / `Degraded` / `Connecting` Pages must still be kept. I accept this deviation from my earlier "not Active" brief.
> - For the suspected PSID retention in dropped staged rows: check whether processed-event retention purges them. If it does not, report it in the PR body as a follow-up. Do not widen scope.
> - When `origin/master` moves, always merge it. Never rebase or force-push.

> **Type:** fix
> **Scope:** `server/omnichannel` (Host inbound pipeline; claim query and record)
> **Depends on:** 140 (merged as PR #195: Facebook Page connect/disconnect with account state)
> **Declared paths:**
> - `server/Nx.Domain/Omnichannel/InboundEventRecord.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelDataReaderMapper.cs`
> - `server/Nx.Host/Omnichannel/InboundHandling.cs`
> - `server/Nx.Host/Omnichannel/InboundEventProcessor.cs`
> - `server/Nx.Host/Omnichannel/MessengerInboundHandler.cs`
> - `server/Nx.Host/Omnichannel/MessengerInboundTranslator.cs`
> - `server/Nx.Host/Omnichannel/OmnichannelHostLogging.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/server/Nx.Host.Tests/MessengerInboundTranslatorTests.cs`
> - `tests/server/Nx.Host.Tests/InboundEventProcessorChannelDispatchTests.cs`
> - `tests/server/Nx.Host.Tests/MessengerInboundIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelInboundRetryStoreIntegrationTests.cs`

## Context

Prompt 140 added Facebook Page connect and disconnect. Disconnect sets the channel account to `Disabled` (reason `disconnected`) and wipes the token. Inbound Messenger events for such a Page are still staged by the Sidecar and then turned into a contact, conversation and message by the Host, so a disconnected Page keeps filling the inbox. The Sidecar must keep answering Meta with 200 and stays unchanged. The Host is the authority: when a claimed Messenger event belongs to a `Disabled` account, the event is marked processed and dropped. It is never dead-lettered and never retried, and it creates no conversation, contact, identity or message. Pages that are re-enabled (reconnected) deliver events normally again. Rules: per-organization isolation (`organization_id` in every query), no PII in logs (`omnichannel`, `do-not-do`).

## Findings

- Verified: the Sidecar resolves a Page id through the global registry, which has no state column — `server/Nx.Infrastructure/Persistence/Omnichannel/ExternalChannelAccountSql.cs:12-16` (`SELECT channel_account_id, organization_id FROM omni_channel_account_registry WHERE channel_kind = $1 AND external_account_uid = $2`).
- Verified: the Sidecar stages every customer message of a resolved Page and only skips unknown Pages (`unknownPage`) — `satellites/Nx.Sidecar/Messenger/MessengerWebhookProcessor.cs:166-172`. It has no account state, so a disabled Page is staged.
- Verified: disconnect updates only `omni_channel_account` (state 5 = Disabled, reason `disconnected`, token wiped) and never touches the registry row — `server/Nx.Infrastructure/Persistence/Omnichannel/FacebookPageAccountSql.cs:39-45`; the registry is written only by `OmnichannelSql.cs:53`. So an unknown-page skip in the Sidecar cannot help for a disabled Page; no Sidecar change.
- Verified: `ChannelAccountState` is `Connecting=1, Active=2, Degraded=3, NeedsRelogin=4, Disabled=5` — `contracts/Nx.Contracts.Omnichannel/Accounts/ChannelAccountState.cs`. Facebook accounts only reach `Active`, `NeedsRelogin` (Graph auth failure, `satellites/Nx.Connector.Messenger/Outbound/MessengerOutboundSender.cs:276`) and `Disabled` (`FacebookPageAccountSql.cs:7`).
- Verified: the Host never reads the state on the inbound path. `MessengerInboundHandler.HandleAsync` parses then applies (`server/Nx.Host/Omnichannel/MessengerInboundHandler.cs:31-42`); `MessengerInboundTranslator` is pure and static (`MessengerInboundTranslator.cs:12`); `InboundEventProcessor.ProcessAsync` dispatches by `ChannelKind` and marks processed after a handling result (`InboundEventProcessor.cs:70-123`); `OmnichannelInboundWorker.ClaimAndProcessAsync` counts outcomes (`OmnichannelInboundWorker.cs:112-139`).
- Verified: precedent for putting account data on the claimed record: the claim query selects the account's `channel_kind` in a correlated subquery (`OmnichannelSql.cs:152-153`), mapped at `OmnichannelDataReaderMapper.cs:120` into `InboundEventRecord.ChannelKind` (`InboundEventRecord.cs:34-38`); the in-memory double does the same (`tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:414-416`).
- Verified: constructor surfaces are pinned, so no new constructor parameter is possible. `OmnichannelInboundWorker` has exactly 14 parameters (`tests/architecture/Nx.Architecture.Tests/OmnichannelInboundWorkerStructureTests.cs:55-61`); `InboundEventProcessor` is capped at 8 constructor parameters and has 8 (`OmnichannelInboundWorkerStructureTests.cs:117-120`, `InboundEventProcessor.cs:40-48`); `InboundEventProcessor.cs` is capped at 197 lines and has 150 (`OmnichannelInboundWorkerStructureTests.cs:84`). `Program.cs` constructs the worker (`server/Nx.Host/Program.cs:~280`) and is owned by prompt 146; do not touch it. Do not raise any architecture cap.
- Verified: the claim runs under `OrganizationDbSession` filtered by `organization_id = $1` and the subquery already filters `a.organization_id = e.organization_id` (`OmnichannelSql.cs:137-153`), so reading the state there stays tenant-scoped.
- Verified (outbound already fails closed, no change needed): `MessengerOutboundSender.DeliverAsync` fails the job with `account_not_active` and no retry unless the account is `FacebookPage` and `Active` (`satellites/Nx.Connector.Messenger/Outbound/MessengerOutboundSender.cs:209-213`); the Host refuses to enqueue a send for a non-Active account (`server/Nx.Application/Omnichannel/Messaging/OutboundMessageService.cs:156`; also `MessageActionService.cs:231,314,349`); the connector supervisor stops serving `Disabled` and `NeedsRelogin` accounts (`satellites/Nx.Connector.Messenger/Runtime/MessengerConnectorSupervisor.cs:113-118`). Do not edit these (prompt 146 owns `satellites/Nx.Connector.Messenger/*`).
- Verified: logging uses `LoggerMessage.Define` delegates in `OmnichannelHostLogging.cs` (ids 3101-3108), because generated logger messages are reserved for central `Internal/Logging.cs` (`OmnichannelHostLogging.cs:10-13`). The next free event id is 3109 (re-check with `grep -n "new EventId(31" server/Nx.Host/Omnichannel/OmnichannelHostLogging.cs`).
- Suspected: a staged `omni_inbound_event` row of a dropped event keeps its raw payload (including the PSID) until the existing processed-event retention removes it. Check with `git grep -n "processed_at" origin/master -- server/Nx.Infrastructure` before writing the PR body; if no purge exists, say so in the PR body and do not add one here.

## Tasks

1. `InboundEventRecord.cs`: add `public ChannelAccountState AccountState { get; init; } = ChannelAccountState.Active;` after `ChannelKind`, with the doc comment "State of the channel account the event belongs to. The claim sets it from the channel account row; the default exists only for hand-built records." Add `using Nx.Contracts.Omnichannel;` only if not already present (it already imports `ChannelKind`'s namespace).
2. `OmnichannelSql.cs` `ClaimInboundEvents` (line 152-153): extend the `RETURNING` list with a second correlated subquery, `(SELECT a.state FROM omni_channel_account AS a WHERE a.organization_id = e.organization_id AND a.id = e.channel_account_id) AS channel_account_state`, as the last column (index 8). Do not write any enum integer literal in SQL.
3. `OmnichannelDataReaderMapper.ReadInboundEventAsync` (line 109-122): add `AccountState = (ChannelAccountState)(byte)reader.GetInt16(8),`. If the claim returns a NULL state (account row missing, which cannot happen under the foreign key), `GetInt16` throws and the processor's transient-failure path retries; do not mask it.
4. `InMemoryOmnichannelStore.cs` (line 414-416): set `with { ChannelKind = account.Kind, AccountState = account.State }`.
5. `InboundHandling.cs`: add `public bool IsDropped { get; private init; }` and `public static InboundHandling Dropped() => new() { IsDropped = true };` with doc "The event is intentionally discarded and must be marked processed without dead-letter, retry or fan-out." Reason this is the right mechanism: the handler is the only layer that knows the channel semantics, the processor already owns "mark processed", and a dedicated outcome keeps the three existing results (applied, action, dead letter) unchanged and testable. A dead-letter code would page admins and count toward the dead-letter backlog; throwing would burn retries.
6. `MessengerInboundTranslator.cs`: add `public static bool AcceptsInbound(InboundEventRecord inbound)` returning `inbound.AccountState != ChannelAccountState.Disabled`, after `ArgumentNullException.ThrowIfNull(inbound)`. Doc comment: only a `Disabled` (disconnected) Page drops events; `NeedsRelogin`, `Degraded` and `Connecting` still deliver real customer messages that Meta will not redeliver, so they are kept and routed normally.
7. `MessengerInboundHandler.HandleAsync`: as the first statement, `if (!MessengerInboundTranslator.AcceptsInbound(inbound)) { return InboundHandling.Dropped(); }`. This must come before `TryParse`, so a malformed payload of a disabled Page is also dropped and never dead-lettered. Do not call any store.
8. `InboundEventProcessor.cs`: add `Dropped` to `InboundEventOutcome` (after `DeadLettered`, so existing numeric values are unchanged). In `ProcessAsync`, directly after the dead-letter check at line 101-106 and before `MarkInboundEventProcessedAsync`, add: if `handling.IsDropped`, call `await _inboundEvents.MarkInboundEventProcessedAsync(organizationId, inbound.Id, ct).ConfigureAwait(false);`, then `_logger.InboundEventDropped(inbound.Id, inbound.ChannelAccountId);`, then `return InboundEventOutcome.Dropped;`. File must stay at most 197 lines; no new constructor parameter.
9. `OmnichannelHostLogging.cs`: add `s_inboundEventDropped` as `LoggerMessage.Define<Guid, Guid>(LogLevel.Information, new EventId(3109, nameof(InboundEventDropped)), "Omnichannel inbound event dropped for a disabled channel account EventId={EventId}, ChannelAccountId={ChannelAccountId}.")` and the extension `public static void InboundEventDropped(this ILogger logger, Guid eventId, Guid channelAccountId)`. No organization id, PSID, page id, name or text may be logged.
10. Leave `OmnichannelInboundWorker.cs` untouched: `Dropped` is neither `Failed` (so `progressed` counts it, line 128) nor `Created` or `Replayed` (so the batch counters stay correct, lines 127 and 129).
11. Unit tests in `tests/server/Nx.Host.Tests/MessengerInboundTranslatorTests.cs` (pure): `AcceptsInbound_ActiveAccount_ReturnsTrue`, `AcceptsInbound_DisabledAccount_ReturnsFalse`, and `[Theory] AcceptsInbound_ConnectingDegradedNeedsRelogin_ReturnsTrue`. Reuse that file's `Event(...)`/`Payload()` helpers with `with { AccountState = ... }`.
12. Unit tests in `tests/server/Nx.Host.Tests/InboundEventProcessorChannelDispatchTests.cs` (NSubstitute, same fixtures as `Process_MessengerKind_AppliesInboundWithPsidAsThreadAndMidAsMessageId`):
    - `Process_MessengerDisabledAccount_DropsWithoutApplyDeadLetterOrRetry`: record `with { AccountState = ChannelAccountState.Disabled }`; outcome is `InboundEventOutcome.Dropped`; `MarkInboundEventProcessedAsync` received exactly once; `ApplyInboundMessageAsync`, `DeadLetterInboundEventAsync`, `ReleaseInboundEventAsync` and `_fanOut.PublishCommittedAsync` received zero calls (assert via `Assert.Empty(...ReceivedCalls())` for the apply store and the fan-out, `DidNotReceive` for dead letter and release).
    - `Process_MessengerDisabledAccountMalformedPayload_DropsInsteadOfDeadLettering`: payload `"{not json"`; outcome `Dropped`; no dead letter.
    - `Process_MessengerDisabledAccount_LogsOnlyEventIdAndChannelAccountId`: using `RecordingLogger`, assert exactly one entry and that its rendered text contains the event id and `ChannelAccountId` and does not contain `Psid`, `Mid`, `Text` constants of the fixture.
    - `Process_MessengerNeedsReloginAccount_StillApplies`: outcome `Created`.
13. Store test in `tests/server/Nx.Application.Tests/OmnichannelInboundRetryStoreIntegrationTests.cs`: `ClaimInboundEvents_ReturnsAccountStateOfTheEventsAccount` — set the seeded account to `Disabled` through `SetChannelAccountStateAsync`, enqueue, claim, assert `AccountState == ChannelAccountState.Disabled`; and a second org's account in `Active` returns `Active` (isolation: an event of org B is never claimed with org A's state).
14. Integration tests in `tests/server/Nx.Host.Tests/MessengerInboundIntegrationTests.cs` (existing PostgreSQL Testcontainers fixture; reuse `SeedAsync`, `StageAsync`, `CreateWorker`, `ScalarAsync`, `Payload`):
    - `Worker_DisabledFacebookPage_CreatesNoConversationContactIdentityOrMessage`: seed a FacebookPage account, `await _stores!.Accounts.SetChannelAccountStateAsync(org, account, ChannelAccountState.Disabled, "disconnected")`, stage `Payload("psid-1","mid-1")`, run `worker.ProcessOrganizationAsync`; assert it returns `0`, `omni_conversation`, `omni_message`, `omni_contact`, `omni_channel_identity` counts for the organization are all `0`, the `omni_inbound_event` row has `processed_at IS NOT NULL AND dead_lettered_at IS NULL AND attempts = 1`, and `_realtime.Messages` is empty.
    - `Worker_DisabledFacebookPageThenReconnected_DeliversLaterEvents`: after the drop above, set the account back to `Active` with `SetChannelAccountStateAsync(org, account, ChannelAccountState.Active, string.Empty)`, stage `Payload("psid-1","mid-2")`, process; assert it returns `1`, exactly one `omni_message` row (`provider_message_id = 'mid-2'`) exists, none for `mid-1`, and `_realtime.Messages` has a single entry.
    - `Worker_DisabledPageInOrgA_DoesNotAffectActivePageInOrgB`: two orgs, org A disabled, org B active, both staged; each `ProcessOrganizationAsync` result is `0` and `1` respectively, and org B's message exists.
    - Every raw SQL in these tests filters by `organization_id` like the existing tests.

## Constraints

- Scope every query by `organization_id`; the new claim column reuses the existing org-scoped subquery pattern. No cross-org lookup, and the isolation test in Task 13/14 is mandatory (`identity-and-deployment`, `testing`, `do-not-do`).
- Never log or store the PSID, Page id, names or text for a dropped event; only `EventId` and `ChannelAccountId` (`omnichannel`, `do-not-do`).
- C# 14 / Native AOT discipline: two-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members, delegates via `LoggerMessage.Define` (no reflection), no `System.Security.Cryptography` in `server/` (`csharp-aot`).
- Plausible wrong fixes, all rejected: (a) dead-lettering or throwing for a disabled Page (pages admins, burns retries, or hides the policy); (b) adding state or a state column to the Sidecar registry (Sidecar must keep returning 200 and has no authority; disconnect leaves the registry row); (c) adding an `IChannelAccountStore` parameter to the handler, processor or worker (breaks the pinned constructor surfaces and needs `Program.cs`, owned by 146); (d) raising any architecture cap; (e) dropping `NeedsRelogin`/`Degraded`/`Connecting` events (irrecoverable customer-message loss; Meta does not redeliver a 200-acknowledged webhook); (f) weakening or deleting existing tests.
- Known limit, to state in the PR body: the state is read at claim time, so an event claimed a few milliseconds before a disconnect commits can still be applied once. This is accepted; making it atomic would require changing `IInboundMessageStore`/Zalo paths. Events dropped while Disabled are not replayed after reconnect (Meta will not resend them). Events staged while Disabled but still unclaimed at reconnect are processed normally.
- Zalo: `ZaloInboundHandler` is unchanged; `AccountState` is channel-agnostic and a later prompt may reuse it.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Do not edit `server/Nx.Host/Program.cs`, `satellites/Nx.Connector.Messenger/*`, deploy files (prompt 146), CI, `nuget.config`, `InMemoryRoutingStore.cs`, `StorageAndManagementTests.cs` (prompt 147) or backup files (prompt 143).

## Definition of done

- [ ] `MessengerInboundHandler.HandleAsync` for an `InboundEventRecord` with `AccountState == ChannelAccountState.Disabled` returns `InboundHandling` with `IsDropped == true`, `DeadLetterCode == null`, `Result == null`, and never calls `IInboundMessageStore.ApplyInboundMessageAsync`.
- [ ] `InboundEventProcessor.ProcessAsync` returns `InboundEventOutcome.Dropped` for it, calls `MarkInboundEventProcessedAsync` exactly once, and calls neither `DeadLetterInboundEventAsync`, `ReleaseInboundEventAsync` nor `IInboundMessageFanOut.PublishCommittedAsync`.
- [ ] The drop log is `OmnichannelHostLogging.InboundEventDropped` (event id `3109`) carrying only `EventId` and `ChannelAccountId`; `Process_MessengerDisabledAccount_LogsOnlyEventIdAndChannelAccountId` passes.
- [ ] `ClaimInboundEventsAsync` returns `AccountState == Disabled` for a disabled account and `Active` for an active one, scoped per organization (`ClaimInboundEvents_ReturnsAccountStateOfTheEventsAccount`).
- [ ] `Worker_DisabledFacebookPage_CreatesNoConversationContactIdentityOrMessage`: counts in `omni_conversation`, `omni_message`, `omni_contact`, `omni_channel_identity` are `0`; the event row has `processed_at IS NOT NULL`, `dead_lettered_at IS NULL`, `attempts = 1`.
- [ ] `Worker_DisabledFacebookPageThenReconnected_DeliversLaterEvents`: after the account is `Active` again, `ProcessOrganizationAsync` returns `1` and `omni_message` holds `mid-2` only.
- [ ] `NeedsRelogin` events are still applied (`Process_MessengerNeedsReloginAccount_StillApplies`).
- [ ] The architecture tests pass unchanged (worker constructor 14 parameters, processor at most 8 parameters and 197 lines); no cap was edited.
- [ ] All `Verification` build and test commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- Any Sidecar change (`satellites/Nx.Sidecar/*`, registry table or resolver): it keeps staging and answering 200.
- Outbound behaviour: already fail-closed for non-Active accounts (see Findings); no connector edit.
- Zalo inbound handling, replaying dropped events after reconnect, purging staged payloads, new wire packets or contracts, migrations, `Program.cs`, architecture-cap changes.
