# 241 — Batch the push outbox outcome writes: one tenant transaction per claimed batch instead of one per job

> **Type:** perf
> **Scope:** `satellites/Nx.FCM` (dispatch/worker), `server` push persistence port, `tests/satellites/Nx.FCM.Tests`, `tests/architecture`
> **Depends on:** none (198 removed `NotificationOutboxEntry.DueAt`; never reintroduce it)
> **Declared paths:**
> - `server/Nx.Domain/Push/PushJobOutcome.cs` (new)
> - `server/Nx.Abstractions/Persistence/Push/IPushDeliveryStore.cs`
> - `server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs`
> - `server/Nx.Infrastructure/Persistence/Push/PushSql.cs`
> - `satellites/Nx.FCM/Delivery/PushDispatcher.cs`
> - `satellites/Nx.FCM/Delivery/PushWorker.cs`
> - `tests/satellites/Nx.FCM.Tests/TestSupport.cs`
> - `tests/satellites/Nx.FCM.Tests/DispatcherTests.cs`
> - `tests/satellites/Nx.FCM.Tests/ProviderTests.cs`
> - `tests/satellites/Nx.FCM.Tests/PushWorkerResilienceTests.cs`
> - `tests/satellites/Nx.FCM.Tests/PushOutcomeBatchingTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/PushOutcomeBatchingStructureTests.cs` (new)
> - `tests/server/Nx.Application.Tests/PostgresPushDeliveryStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/PostgresPushJobExpiryIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/DeferredSessionAdoptionIntegrationTests.cs`

## Context

`Nx.FCM` claims up to 100 `notification_outbox` rows per organization in one statement, then dispatches each job concurrently. But every job then records its result with its own store call, and each store call opens its own pooled connection, `BEGIN`, tenant pin, statement and `COMMIT` (`OrganizationDbSession.OpenDeferredAsync`). A full batch therefore costs up to 100 extra tenant transactions, plus one more per dead device. The outcomes are independent rows of one organization, so they can be written in one transaction with a constant number of statements. This prompt moves outcome persistence out of `PushDispatcher` (which currently does two jobs: send and persist) into a single batched port call made by `PushWorker`. No wire, contract or migration change; no change to retry/expiry/stale-claim semantics. Privacy is unchanged: only ids, state, short machine codes and due times are written; never message text or tokens.

## Findings

- Verified: the worker claims a batch with one store call, then starts one `DispatchSafeAsync` per job — `satellites/Nx.FCM/Delivery/PushWorker.cs:134-146`.
- Verified: the dispatcher writes outcomes itself, one store call per job (`MarkPushJobNoDeviceAsync` at `PushDispatcher.cs:49` and `:64` and `:128`, `MarkPushJobSentAsync` `:109`, `RetryPushJobAsync` `:115`, `FailPushJobAsync` `:119` and `:124`) and one `InvalidateDeviceAsync` per dead device (`:89`).
- Verified: each of those store methods runs `ExecuteAsync`, which opens its own `OrganizationDbSession` and commits — `server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs:138-155` and `:256-271`.
- Verified: the SQL is per-row (`WHERE organization_id = $1 AND id = $2 AND state = Sending`) — `server/Nx.Infrastructure/Persistence/Push/PushSql.cs:53-69` and `:90-94`.
- Verified: the five per-row methods have exactly these production callers and no others: `PushDispatcher` (grep `MarkPushJob|RetryPushJob|FailPushJob|InvalidateDeviceAsync` over `*.cs`); the only other users are `tests/satellites/Nx.FCM.Tests/TestSupport.cs:164-192`, `PostgresPushDeliveryStoreIntegrationTests.cs:134-206`, `PostgresPushJobExpiryIntegrationTests.cs:115,138,141`, `DeferredSessionAdoptionIntegrationTests.cs:228-230,286`.
- Verified: `DispatchSafeAsync` leaves a timed-out or faulted job in `sending` for the stale-claim sweep (`PushWorker.cs:150-168`); that at-least-once behaviour must remain.
- Verified: the existing turn-counting pattern is `MeasureTurnsAsync` in `tests/server/Nx.Application.Tests/DeferredSessionAdoptionIntegrationTests.cs:319` (used at `:228-232`).
- Verified: `StoreInterfaceCallerGuardTests` already fails when a port method has no production caller (`tests/architecture/Nx.Architecture.Tests/StoreInterfaceCallerGuardTests.cs:21-24`), so the five old methods must be deleted, not kept.
- Verified: existing tests assert outcomes through `FakePushStore.Sent/Failed/NoDevice/Retried/Invalidated` (`TestSupport.cs:98-103`, e.g. `DispatcherTests.cs:53-58`, `ProviderTests.cs:95-99`); the worker tests wait on `FakePushStore.OnChanged` (`PushWorkerResilienceTests.cs:80`, `:91-100`) and assert `store.Calls == ["release","expire","claim"]` (`:134`).
- Suspected (check, do not assume): sender-level retry/backoff duplication (`ProviderHttp.TransientOrNull` is already shared; `WnsSender.cs:53-69` vs `ApnsSender`/`FcmSender` status maps differ per provider). Leave senders alone.

## Tasks

1. **Domain value** `server/Nx.Domain/Push/PushJobOutcome.cs` (2-line PPN header, explicit types): `public sealed record PushJobOutcome` with `required Guid OutboxId`, `required PushDeliveryState State` (only `Sent`, `Pending` = retry, `Failed`, `NoDevice` are valid), `required string FailureCode` (empty for `Sent`), `DateTimeOffset? DueAt` (required when `State == Pending`), and `IReadOnlyList<Guid> InvalidatedDeviceIds` (default empty). XML docs on every member.
2. **Port** `IPushDeliveryStore`: delete `MarkPushJobSentAsync`, `MarkPushJobNoDeviceAsync`, `RetryPushJobAsync`, `FailPushJobAsync`, `InvalidateDeviceAsync`; add `Task RecordPushOutcomesAsync(OrganizationId organizationId, IReadOnlyList<PushJobOutcome> outcomes, CancellationToken ct = default)` documented as "records all outcomes of one claimed batch in one tenant transaction; only rows still in `Sending` change; empty list is a no-op that opens no connection".
3. **SQL** `PushSql.cs`: delete `MarkPushJobSent`, `MarkPushJobTerminal`, `RetryPushJob`, `InvalidateDevice`; add array-based statements, each scoped by `organization_id = $1` and (for outbox rows) `state = Sending`, with explicit casts so the SQL smoke runner can prepare them: `MarkPushJobsSent` (`id = ANY($2::uuid[])`, `sent_at = $3`), `MarkPushJobsTerminal` (`UPDATE ... FROM unnest($2::uuid[], $3::smallint[], $4::text[])`, sets `state`, `last_error`), `RetryPushJobs` (`unnest($2::uuid[], $3::timestamptz[], $4::text[])`, state Pending, `claimed_at = NULL`, `due_at`, `last_error`), `InvalidateDevices` (`id = ANY($2::uuid[]) AND invalidated_at IS NULL`, `$3` timestamp). Keep the existing `Truncate(...)` (200 chars) on codes.
4. **Store** `PostgresPushDeliveryStore.RecordPushOutcomesAsync`: return immediately when `outcomes.Count == 0`; otherwise one `OrganizationDbSession.OpenDeferredAsync` (or `OpenAsync`) session, execute only the statements whose group is non-empty (at most 4, independent of batch size), one `CommitAsync`. Delete the now-unused per-row `ExecuteAsync` helper if nothing else uses it (keep `ExecuteCountAsync`, still used). Throw `ArgumentException` for a `Pending` outcome with null `DueAt`.
5. **Dispatcher** `PushDispatcher`: remove the `IPushDeliveryStore` dependency and field entirely; change to `public async Task<PushJobOutcome> DispatchAsync(PushJob job, CancellationToken ct)` that returns the outcome the old code would have written (same codes: `no_device`, `provider_disabled`, `all_tokens_invalid`, `rejected`, `retries_exhausted`; retry `DueAt = this._timeProvider.GetUtcNow() + delay` with the same `PushRetryPolicy.NextDelay` call; `InvalidatedDeviceIds` = devices with `PushOutcome.InvalidToken`; also set on the `Sent`, `Retry`, `Rejected` outcomes exactly as before). Keep the log calls and fingerprinting untouched; never log tokens or message text.
6. **Worker** `PushWorker.ProcessOrganizationAsync`: collect outcomes from the concurrent dispatches into a `PushJobOutcome?[]` indexed like `jobs` (change `DispatchSafeAsync` to return `PushJobOutcome?`, `null` on timeout/fault, preserving the current log lines and leaving the row `sending`), `await Task.WhenAll`, then make exactly one `_store.RecordPushOutcomesAsync(organization, outcomes-without-nulls, ct)` call. If that call throws, let it propagate (existing `ConsumeAsync` catch logs `PushOrganizationFailed`; rows stay `sending` and the stale-claim sweep recovers them — at-least-once, same as today). Return value (`jobs.Count == ClaimBatchSize`) unchanged.
7. **Test double** `TestSupport.cs`: delete the five old members; implement `RecordPushOutcomesAsync` so it appends `"record"` to `Calls`, bumps a new `public int RecordCalls`, fills the existing `Sent/Failed/NoDevice/Retried/Invalidated` lists from each outcome (so existing assertions keep working), then invokes `OnChanged`. Do not reintroduce `DueAt` on `NotificationOutboxEntry`.
8. **Update existing FCM tests**: `PushDispatcherHarness` (`DispatcherTests.cs:18-41`) builds the dispatcher without a store, and its `DispatchAsync` passes the returned outcome to `store.RecordPushOutcomesAsync` so existing `DispatcherTests`/`ProviderTests` assertions stay valid; adapt `PushWorkerResilienceTests` (`NewDispatcher`, and the `["release","expire","claim"]` call-order assertion now includes the `"record"` call) without weakening any assertion, timeout or wait.
9. **New behaviour test** `tests/satellites/Nx.FCM.Tests/PushOutcomeBatchingTests.cs`:
   - `ProcessOrganization_FullBatch_RecordsAllOutcomesInOneStoreCall`: claim `PushWorker.ClaimBatchSize` jobs (mix: no devices, a device whose `ScriptedSender` returns Accepted, one returning InvalidToken, one Retry); assert `store.RecordCalls == 1` and the single call carried all 100 outcomes with the expected states/codes/device ids.
   - `ProcessOrganization_CallCountIsIndependentOfBatchSize`: batches of 1 and 100 both yield `RecordCalls == 1` per `ProcessOrganizationAsync`.
   - `ProcessOrganization_TimedOutJob_IsNotRecorded_OthersAre`: one job whose sender never completes with a short `jobDispatchTimeout` is absent from the recorded outcomes while its sibling is recorded.
   - `ProcessOrganization_NoJobs_DoesNotCallRecord`.
   - `PushJobOutcome_Contains_NoMessageTextOrToken`: assert via reflection that `PushJobOutcome` public properties are only `OutboxId`, `State`, `FailureCode`, `DueAt`, `InvalidatedDeviceIds`.
10. **New architecture test** `tests/architecture/Nx.Architecture.Tests/PushOutcomeBatchingStructureTests.cs` (read source via `RepositoryLayout.Root`, like `StoreInterfaceCallerGuardTests`): (a) `IPushDeliveryStore` has no method named `MarkPushJobSentAsync|MarkPushJobNoDeviceAsync|RetryPushJobAsync|FailPushJobAsync|InvalidateDeviceAsync` and has `RecordPushOutcomesAsync`; (b) `satellites/Nx.FCM/Delivery/PushDispatcher.cs` contains no `IPushDeliveryStore` and no `_store`/`this.store` reference (a dispatcher must not persist); (c) `PushWorker.cs` contains exactly one `RecordPushOutcomesAsync` call site and no `MarkPushJob`; (d) `PushSql.cs` has no `MarkPushJobSent`, `MarkPushJobTerminal`, `RetryPushJob` or `const string InvalidateDevice =` (the batch names are `...Jobs`/`...Devices`); (e) no file under `satellites/Nx.FCM` references `Nx.Infrastructure`.
11. **Integration tests (CI only; the executor has no Docker — build them, do not run, say so in the PR body)**: migrate the three files' per-row calls to `RecordPushOutcomesAsync` with single-element outcomes (keep every existing assertion). Add to `PostgresPushDeliveryStoreIntegrationTests`: `RecordPushOutcomes_MixedBatch_UpdatesOnlySendingRowsOfThatOrganization` (Sent/Retry/Failed/NoDevice/invalidated-device states for one organization; the same ids submitted under another organization change nothing; a row not in `Sending` is untouched). Add to `DeferredSessionAdoptionIntegrationTests`: `RecordPushOutcomes_TurnCount_IsIndependentOfBatchSize` using `MeasureTurnsAsync` — outcomes for 1 row vs 25 rows yield an equal turn count.

## Constraints

- Skills: `csharp-aot`, `testing`, `do-not-do`, `review-gates`, `identity-and-deployment` (tenancy). Hand-written Npgsql SQL only, no Dapper/ORM, every statement filtered by `organization_id` under forced RLS; the new SQL is auto-checked by the SQL smoke/tenant-isolation guard tests, so it must prepare cleanly.
- 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, no `Nx`-prefixed type names, never write "Org" (write "Organization"), no `System.Security.Cryptography` in `server/`.
- Plausible wrong fixes: (1) keeping the five per-row port methods "for compatibility" (the caller-guard test then fails and it is dead code); (2) wrapping the per-job calls in one outer transaction while the dispatcher still persists (does not remove the per-statement cost and keeps the double responsibility); (3) a per-job `Task.Run` fan-out of writes; (4) swallowing a `RecordPushOutcomesAsync` exception so rows look delivered (they must stay `sending` for the stale sweep).
- Do not add a per-file line-count pin or cap anywhere; the architecture test is structural only. No new migration, no wire contract, no packet.
- Never skip a test or raise a timeout. Stay strictly inside `Declared paths`; anything else is a blocker issue.

## Definition of done

- [ ] `IPushDeliveryStore` exposes `RecordPushOutcomesAsync(OrganizationId, IReadOnlyList<PushJobOutcome>, CancellationToken)` and none of `MarkPushJobSentAsync`, `MarkPushJobNoDeviceAsync`, `RetryPushJobAsync`, `FailPushJobAsync`, `InvalidateDeviceAsync`.
- [ ] `PushDispatcher` has no `IPushDeliveryStore` field and returns a `PushJobOutcome`; the codes `no_device`, `provider_disabled`, `all_tokens_invalid`, `rejected`, `retries_exhausted` and the retry delay from `PushRetryPolicy.NextDelay` are unchanged (existing `DispatcherTests` pass untouched in their assertions).
- [ ] `PushOutcomeBatchingTests.ProcessOrganization_FullBatch_RecordsAllOutcomesInOneStoreCall` asserts `RecordCalls == 1` with 100 outcomes; `ProcessOrganization_TimedOutJob_IsNotRecorded_OthersAre` passes.
- [ ] `PushOutcomeBatchingStructureTests` fails if the dispatcher regains a store reference, a per-row port method or per-row SQL constant returns, or the worker calls `RecordPushOutcomesAsync` more than once.
- [ ] Integration tests above compile; CI runs them (stated in the PR body as not run locally).
- [ ] Every command under `Verification` exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, target .csproj directly:
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
```

## Out of scope

- Merging `ReleaseStaleClaims` + `ExpireStalePushJobs` into one call (2 statements per organization pass, not per job), changing the claim SQL, batch size, sweep interval or retry schedule.
- De-duplicating the per-provider status mapping in `FcmSender`/`ApnsSender`/`WnsSender`; anything in `satellites/Nx.Sidecar` (webhook verify/presign/healthz showed no per-row loop or dead member worth a change in this pass).
- Any wire contract, migration, packet, or `NotificationOutboxEntry` shape change.
