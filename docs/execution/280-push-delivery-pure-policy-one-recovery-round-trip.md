# 280 — Push delivery: pure delivery policy in Nx.Domain, one maintenance round trip per organization sweep, no duplicated retry budget or failure codes

> **Type:** refactor
> **Scope:** `satellites/fcm` (dispatcher, worker, sender result type) + `server/push` (`Nx.Domain` policy, `Nx.Abstractions` port, `Nx.Infrastructure` store and SQL) plus tests
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Domain/Push/PushDeviceOutcome.cs` (new)
> - `server/Nx.Domain/Push/PushDeliveryPolicy.cs` (new)
> - `server/Nx.Domain/Push/PushDeliveryFailureCodes.cs` (new)
> - `server/Nx.Domain/Push/PushRecoveryResult.cs` (new)
> - `server/Nx.Abstractions/Persistence/Push/IPushDeliveryStore.cs`
> - `server/Nx.Infrastructure/Persistence/Push/PushSql.cs`
> - `server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs`
> - `satellites/Nx.FCM/Delivery/PushDispatcher.cs`
> - `satellites/Nx.FCM/Delivery/PushWorker.cs`
> - `satellites/Nx.FCM/Delivery/PushRetryPolicy.cs` (delete)
> - `satellites/Nx.FCM/Providers/PushSendResult.cs`
> - `satellites/Nx.FCM/Providers/ProviderHttp.cs`
> - `satellites/Nx.FCM/Providers/Fcm/FcmSender.cs`
> - `satellites/Nx.FCM/Providers/Apns/ApnsSender.cs`
> - `satellites/Nx.FCM/Providers/Wns/WnsSender.cs`
> - `tests/satellites/Nx.FCM.Tests/TestSupport.cs`
> - `tests/satellites/Nx.FCM.Tests/DispatcherTests.cs`
> - `tests/satellites/Nx.FCM.Tests/ProviderTests.cs`
> - `tests/satellites/Nx.FCM.Tests/PushOutcomeBatchingTests.cs`
> - `tests/satellites/Nx.FCM.Tests/PushWorkerResilienceTests.cs`
> - `tests/server/Nx.Application.Tests/PushDeliveryPolicyTests.cs` (new)
> - `tests/server/Nx.Application.Tests/PostgresPushDeliveryStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/PostgresPushJobExpiryIntegrationTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/PushDeliveryPolicyStructureTests.cs` (new)

## Context

Standing owner request: refactor toward DDD/SOLID, optimise performance, delete dead code, and lock everything with tests. A survey of the push satellite, the Sidecar and the push producer side found the producer and device-registry paths already set-based (prompts 241, 243, 246, 257: `FanOutMessage` inserts all outbox rows in one `unnest` statement, outcomes and device invalidations are batched), and the Sidecar already guarded by `SidecarWebhookStructureTests` (three endpoint groups, constant-time signature check, cleared pooled buffers). No provably unreferenced production member was found in these areas, so this prompt deletes none. It does fix three provable problems: (1) the per-job delivery decision (aggregating device results, the retry budget and backoff, and the failure codes) lives inline in the satellite dispatcher, and the retry budget `5` and the codes `retries_exhausted` / `stale_claim` / `expired` are duplicated as SQL literals in `Nx.Infrastructure`, so the two can drift; (2) every 15-second sweep runs two separate tenant sessions (connection, transaction, tenant pin, commit) before each claim, for every organization, to run two tiny maintenance `UPDATE`s; (3) nothing locks (1) and (2). Prompt 271's candidate (moving dispatcher outcome aggregation and `PushRetryPolicy` into a pure policy, which needs a device-outcome enum) is evaluated and adopted in the minimal form below. Behaviour is identical, no wire change, no schema change (latest migration is `0023_storage_object_key_index.sql`; none is added), push payloads are untouched (they never carry message text).

## Findings

- Verified: the aggregation of per-device results is an inline loop plus a four-way decision inside `PushDispatcher.DispatchAsync` — any accepted device means `Sent`; else any retry means `Pending` with `PushRetryPolicy.NextDelay(entry.Attempts, retryAfter)` or `Failed`/`retries_exhausted` when it returns `null`; else any rejection means `Failed`/`rejected`; else `NoDevice`/`all_tokens_invalid`; the largest `RetryAfter` among retry results wins — `satellites/Nx.FCM/Delivery/PushDispatcher.cs:68-121`.
- Verified: the retry schedule is a satellite-internal static class (`MaxAttempts = 5`, delays 10 s / 1 min / 5 min / 30 min, a provider hint may only lengthen) — `satellites/Nx.FCM/Delivery/PushRetryPolicy.cs:9-35`; it is tested only by one test in the provider test file — `tests/satellites/Nx.FCM.Tests/ProviderTests.cs:324-331`.
- Verified: the SQL repeats the retry budget as a literal: `ReleaseStaleClaims` uses `attempts >= 5` and the codes `'retries_exhausted'` and `'stale_claim'`, `ExpireStalePushJobs` uses `'expired'` — `server/Nx.Infrastructure/Persistence/Push/PushSql.cs:74-88`. `Nx.Infrastructure` cannot reference `Nx.FCM`, so nothing ties the SQL `5` to `PushRetryPolicy.MaxAttempts`. The dispatcher spells the codes as string literals (`no_device`, `provider_disabled`, `retries_exhausted`, `rejected`, `all_tokens_invalid`, `retry`) — `PushDispatcher.cs:43,57,112,116,120,121`.
- Verified: `PushOutcome` (`Accepted`, `InvalidToken`, `Retry`, `Rejected`) is declared inside the satellite assembly next to `PushSendResult` and is used by the three senders, `ProviderHttp` and the dispatcher: `satellites/Nx.FCM/Providers/PushSendResult.cs:9-28`; `FcmSender.cs:54,64,65`; `ApnsSender.cs:40,64,70,76,84`; `WnsSender.cs:35,55,61,66,69`; `ProviderHttp.cs:48`; `PushDispatcher.cs:78-87,147,153`. Tests use it in `tests/satellites/Nx.FCM.Tests/ProviderTests.cs` (10 places), `DispatcherTests.cs` (3), `PushOutcomeBatchingTests.cs` (2).
- Verified: `PushWorker.ProcessOrganizationAsync` runs `ReleaseStaleClaimsAsync`, then `ExpireStalePushJobsAsync`, then `ClaimPushJobsAsync`, each as its own call — `satellites/Nx.FCM/Delivery/PushWorker.cs:127-134`. The sweep enqueues every organization every 15 s (`SweepLoopAsync` + `SweepAsync`, `PushWorker.cs:215-244`), so an idle organization costs three tenant sessions per sweep (release, expire, claim).
- Verified: each store method opens its own session: `ReleaseStaleClaimsAsync` (`OpenDeferredAsync`, one statement, commit) — `PostgresPushDeliveryStore.cs:217-229`; `ExpireStalePushJobsAsync` goes through `ExecuteCountAsync` (another `OpenDeferredAsync`, one statement, commit) — `PostgresPushDeliveryStore.cs:355-378`. The two statements touch disjoint states (`sending` vs `pending`) but run in the order release then expire, and a released row can then be expired in the same turn.
- Verified: the only callers are `PushWorker.cs:127-128`, the test double `tests/satellites/Nx.FCM.Tests/TestSupport.cs:209-228`, `tests/server/Nx.Application.Tests/PostgresPushDeliveryStoreIntegrationTests.cs:267,272`, `tests/server/Nx.Application.Tests/PostgresPushJobExpiryIntegrationTests.cs:81,100`. `git grep` over `server`, `satellites`, `app` finds no other use.
- Verified: an existing test pins the call order `["release", "expire", "claim", "record"]` and the expiry age — `tests/satellites/Nx.FCM.Tests/PushWorkerResilienceTests.cs:134-137`; the store test double records calls in `FakePushStore.Calls` — `TestSupport.cs:111-228`.
- Verified: the repository's pattern for pure static policies is a `public static class` in `Nx.Domain` with non-async public static methods, guarded by reflection in an architecture test — `server/Nx.Domain/Chat/NotificationPolicy.cs:10-12`; `tests/architecture/Nx.Architecture.Tests/OmnichannelRulesBoundaryTests.cs:27-55` (model the new guard on it). `Nx.Domain` already holds `PushDeliveryState`, `PushJob`, `PushJobOutcome` (`server/Nx.Domain/Push/`).
- Verified: SQL constants use `$"""` raw strings with `const` string interpolation of `SqlEnumValues` constants (`PushSql.cs:4,30-44`); a `const string` interpolation accepts only `const string` operands, so `int` constants cannot be interpolated and the attempt budget must be a bound parameter. The SQL smoke catalog auto-discovers every `const string` on `*Sql` types (`tests/server/Nx.Application.Tests/SqlSmokeCatalog.cs`); `ReleaseStaleClaims` has no `ExplicitParameterTypes` entry today and the new parameter is cast (`$3::int`) so none is needed.
- Verified: the producer and registry sides need no change: `FanOutMessage` is one statement (`server/Nx.Infrastructure/Persistence/Chat/ChatSql.Send.cs:63-79`); `PushDeviceService.RegisterAsync` is upsert plus trim (two statements, on a user-initiated rare path) — `server/Nx.Application/Push/PushDeviceService.cs:49-66`.
- Verified: Sidecar is already structurally locked (`tests/architecture/Nx.Architecture.Tests/SidecarWebhookStructureTests.cs`); the per-event staging transaction in `MessengerWebhookProcessor.ProcessAsync` is the documented store contract (`satellites/Nx.Sidecar/Messenger/MessengerWebhookProcessor.cs:130-134,205`) and `IInboundEventStore` is shared with Zalo and many tests, so it is not touched here.
- Suspected (not part of this prompt, do not act): a single "which organizations have due work" read would let the sweep skip idle organizations entirely; it needs a new global statement allowlisted in the tenant isolation guard and an index decision (next migration would be `0024`), so it is a separate prompt.

## Tasks

### A. Pure delivery policy in Nx.Domain

1. `server/Nx.Domain/Push/PushDeviceOutcome.cs` (new, 2-line header): `public enum PushDeviceOutcome { Accepted, InvalidToken, Retry, Rejected }` with the four XML doc lines copied from the current `PushOutcome` (`PushSendResult.cs:11-21`).
2. `server/Nx.Domain/Push/PushDeliveryFailureCodes.cs` (new): `public static class PushDeliveryFailureCodes` with `public const string` members `Retry = "retry"`, `RetriesExhausted = "retries_exhausted"`, `Rejected = "rejected"`, `AllTokensInvalid = "all_tokens_invalid"`, `NoDevice = "no_device"`, `ProviderDisabled = "provider_disabled"`, `StaleClaim = "stale_claim"`, `Expired = "expired"`. Values are exactly today's literals; add a doc line each.
3. `server/Nx.Domain/Push/PushDeliveryPolicy.cs` (new): `public static class PushDeliveryPolicy` with
   - `public const int MaxAttempts = 5;` and the private delay table (10 s, 1 min, 5 min, 30 min) moved verbatim from `PushRetryPolicy`;
   - `public static TimeSpan? NextDelay(int attempts, TimeSpan? retryAfter)` — body moved verbatim from `PushRetryPolicy.NextDelay`;
   - `public static PushDeliveryVerdict Decide(ReadOnlySpan<PushDeviceResult> results, int attempts)` implementing the four-way rule of `PushDispatcher.cs:100-121` (accepted wins; else retry with the largest `RetryAfter` hint among retry results fed to `NextDelay(attempts, hint)`, `null` delay gives `Failed` + `RetriesExhausted`; else any `Rejected` gives `Failed` + `Rejected`; else — including an empty span — `NoDevice` + `AllTokensInvalid`);
   - two public positional record structs declared in the same file: `PushDeviceResult(PushDeviceOutcome Outcome, TimeSpan? RetryAfter)` and `PushDeliveryVerdict(PushDeliveryState State, string FailureCode, TimeSpan? RetryDelay)`; the verdict for success carries `FailureCode = string.Empty` and `RetryDelay = null`; a retry verdict carries `PushDeliveryState.Pending`, `PushDeliveryFailureCodes.Retry` and the delay.
   Method is synchronous, takes no `TimeProvider`, no `CancellationToken`, no logger (the dispatcher adds `now`).
4. `server/Nx.Domain/Push/PushRecoveryResult.cs` (new): `public readonly record struct PushRecoveryResult(int Released, int Expired)` with a doc line (rows returned from `sending` to `pending` or `failed`; rows failed as expired).

### B. Dispatcher uses the policy; satellite-local policy and enum are deleted

5. `satellites/Nx.FCM/Providers/PushSendResult.cs`: delete the `PushOutcome` enum; `PushSendResult.Outcome` becomes `Nx.Domain.Push.PushDeviceOutcome` (add `using Nx.Domain.Push;`); `Accepted(int)` uses `PushDeviceOutcome.Accepted`. Everything else in the file is unchanged.
6. Mechanical rename `PushOutcome.` to `PushDeviceOutcome.` (add `using Nx.Domain.Push;` where missing, remove usings that become unused) in `FcmSender.cs`, `ApnsSender.cs`, `WnsSender.cs`, `ProviderHttp.cs` (the production lines listed in Findings). Do not change any code or error string.
7. `satellites/Nx.FCM/Delivery/PushDispatcher.cs` (`DispatchAsync`): keep the `job.Devices.Count == 0` and `targets.Count == 0` early returns but use `PushDeliveryFailureCodes.NoDevice` / `PushDeliveryFailureCodes.ProviderDisabled`. After `Task.WhenAll(sends)`, replace the `accepted/retry/rejected/retryAfter` flags and the final four-way decision with: one loop that fills `PushDeviceResult[] mapped` and `List<Guid> invalidated` (an `InvalidToken` result adds `targets[i].Id`), one call `PushDeliveryVerdict verdict = PushDeliveryPolicy.Decide(mapped, entry.Attempts);`, and one `PushJobOutcome` built from the verdict (`DueAt = _timeProvider.GetUtcNow() + delay` only when `verdict.RetryDelay is { } delay`; `FailureCode = verdict.FailureCode`; `InvalidatedDeviceIds = invalidated`). `NoDevice(...)`/`Failed(...)` private helpers may stay for the two early returns. `SendOneAsync` is unchanged except it constructs `PushDeviceOutcome.Retry`. The privacy-relevant code (`PushPayloadBuilder.Build`, logging of ids and fingerprints only) must not change.
8. Delete `satellites/Nx.FCM/Delivery/PushRetryPolicy.cs`.

### C. One maintenance round trip per organization sweep

9. `server/Nx.Abstractions/Persistence/Push/IPushDeliveryStore.cs`: remove `ReleaseStaleClaimsAsync` and `ExpireStalePushJobsAsync`; add `Task<PushRecoveryResult> RecoverPushJobsAsync(OrganizationId organizationId, TimeSpan staleClaimAge, TimeSpan maxJobAge, CancellationToken ct = default);` with a doc comment that it runs both maintenance statements in one tenant transaction, release first, then expire, and returns the two row counts.
10. `server/Nx.Infrastructure/Persistence/Push/PushSql.cs`:
    - `ReleaseStaleClaims`: replace `attempts >= 5` with `attempts >= $3::int` (both places) and replace the literals `'retries_exhausted'` / `'stale_claim'` with `'{PushDeliveryFailureCodes.RetriesExhausted}'` / `'{PushDeliveryFailureCodes.StaleClaim}'` (add `using Nx.Domain.Push;`). Parameters: `$1` organization, `$2` cutoff, `$3` max attempts.
    - `ExpireStalePushJobs`: replace `'expired'` with `'{PushDeliveryFailureCodes.Expired}'`. Parameters unchanged.
    - Update the class summary line only if it names removed items; leave every other statement untouched.
11. `server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs`: delete `ReleaseStaleClaimsAsync` and `ExpireStalePushJobsAsync`; add `RecoverPushJobsAsync`: `ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxJobAge.TotalSeconds)`; open one `OrganizationDbSession.OpenDeferredAsync`; run `PushSql.ReleaseStaleClaims` as the first command (`session.CreateFirstCommand`, parameters organization, `(now - staleClaimAge).ToUniversalTime()`, `PushDeliveryPolicy.MaxAttempts`) via `session.ExecuteFirstNonQueryAsync`; run `PushSql.ExpireStalePushJobs` as a second `NpgsqlCommand` on `session.Connection` / `session.Transaction` (parameters organization, `maxJobAge.TotalSeconds`) via `ExecuteNonQueryAsync`; `CommitAsync`; return `new PushRecoveryResult(released, expired)`. Order stays release then expire. `ExecuteCountAsync` stays (other methods use it).
12. `satellites/Nx.FCM/Delivery/PushWorker.cs` (`ProcessOrganizationAsync`): replace the two calls with `PushRecoveryResult recovery = await _store.RecoverPushJobsAsync(organization, StaleClaimAge, MaxJobAge, ct).ConfigureAwait(false);` and keep `if (recovery.Expired > 0) _logger.PushJobsExpired(organization.Value, recovery.Expired);`. Nothing else in the worker changes.

### D. Tests

13. `tests/server/Nx.Application.Tests/PushDeliveryPolicyTests.cs` (new, xUnit, namespace `Nx.Application.Tests`): decision-table tests with exact values, no time source needed:
    - `Decide_AnyAccepted_IsSent_EvenWithRetryRejectedAndInvalidSiblings` (`State == Sent`, `FailureCode == ""`, `RetryDelay == null`);
    - `Decide_RetryOnly_SchedulesTheBackoffForTheAttemptCount` — `[Theory]` attempts 1/2/3/4 give 10 s / 60 s / 300 s / 1800 s, state `Pending`, code `"retry"`;
    - `Decide_RetryAtFifthAttempt_FailsAsRetriesExhausted` (attempts 5 and 6: `Failed`, `"retries_exhausted"`, `RetryDelay == null`);
    - `Decide_RetryAfterHint_OnlyLengthens_AndLargestHintAmongRetriesWins` (hints 1 s and 10 min on attempt 1 give 10 min; hint 1 s on attempt 2 gives 60 s; a hint carried by a non-retry result is ignored);
    - `Decide_RetryBeatsRejected_WhenNoDeviceAccepted` (retry + rejected gives `Pending`);
    - `Decide_RejectedWithoutRetry_IsFailedRejected`; `Decide_OnlyInvalidTokens_IsNoDeviceAllTokensInvalid`; `Decide_EmptyResults_IsNoDeviceAllTokensInvalid`;
    - `NextDelay_KeepsTheTenSecondOneFiveThirtyMinuteSchedule` (move the five asserts of `ProviderTests.PushRetryPolicy_UsesTenSecondOneFiveThirtyMinuteSchedule` here against `PushDeliveryPolicy.NextDelay`, including the hint case at `ProviderTests.cs:331`);
    - `FailureCodes_AreTheWireStableLiterals` asserting each `PushDeliveryFailureCodes` value equals its literal string.
14. `tests/satellites/Nx.FCM.Tests/ProviderTests.cs`: delete `PushRetryPolicy_UsesTenSecondOneFiveThirtyMinuteSchedule` (moved in step 13) and rename `PushOutcome` to `PushDeviceOutcome` elsewhere in the file. `DispatcherTests.cs` and `PushOutcomeBatchingTests.cs`: rename only (`PushOutcome.` to `PushDeviceOutcome.`); existing assertions (`retries_exhausted` after five attempts, backoff seconds, `provider_disabled`, `no_device`, sibling invalidation) must pass unedited. Add to `DispatcherTests.cs`: `MixedRetryAndInvalid_SchedulesRetry_AndStillInvalidatesTheDeadDevice` (one device returns `Retry`, one `InvalidToken`: `store.Retried` has one entry and `store.Invalidated == [dead.Id]`), `RetryAfterHintLongerThanBackoff_IsUsedAsDueAt` (hint 10 min on attempt 1: due at epoch + 600 s).
15. `tests/satellites/Nx.FCM.Tests/TestSupport.cs`: in `FakePushStore` replace `ReleaseStaleClaimsAsync` and `ExpireStalePushJobsAsync` with `RecoverPushJobsAsync` that appends `"recover"` to `Calls`, records `(staleClaimAge, maxJobAge)` in a new `List<(TimeSpan StaleClaimAge, TimeSpan MaxJobAge)> Recovered` and returns `new PushRecoveryResult(0, this.ExpireResult)`; remove the now-unused `Expired` list.
16. `tests/satellites/Nx.FCM.Tests/PushWorkerResilienceTests.cs`: update `ProcessOrganization_ReleasesThenExpiresThenClaims_OncePerCall` (rename to `ProcessOrganization_RecoversThenClaims_OncePerCall`): `Assert.Equal(["recover", "claim", "record"], store.Calls);` and the single `Recovered` entry equals `(PushWorker.StaleClaimAge, PushWorker.MaxJobAge)` with `PushWorker.MaxJobAge == TimeSpan.FromHours(1)`. Add `ProcessOrganization_IdleOrganization_UsesExactlyTwoStoreCalls`: empty claim script gives `store.Calls == ["recover", "claim"]` (this is the behavioural lock for the round-trip reduction: previously three calls).
17. `tests/server/Nx.Application.Tests/PostgresPushDeliveryStoreIntegrationTests.cs` (lines 267 and 272) and `PostgresPushJobExpiryIntegrationTests.cs` (lines 81 and 100) (Testcontainers, CI only; you cannot run them): switch to `RecoverPushJobsAsync(organization, TimeSpan.FromMinutes(5), TimeSpan.FromHours(1))`, using `.Released` / `.Expired` where the old return value was asserted; keep every state assertion. Add to the expiry file `RecoverPushJobs_ReleasesStaleThenExpiresOld_InOneCall`: one pending row due 2 hours ago, one sending row claimed 1 hour ago with attempts 1, one sending row claimed 1 hour ago with attempts 5; after one call: result `(Released: 2, Expired: 1)`, states are failed (old pending, last_error `expired`), pending (released), failed (attempts 5, last_error `retries_exhausted`); a row of another organization is untouched. (The released row has `due_at` of its insert time, so it must be inserted with a recent `dueAgo` to survive the expiry step in the same call; use `"1 minute"` for it.)
18. `tests/architecture/Nx.Architecture.Tests/PushDeliveryPolicyStructureTests.cs` (new, namespace `Nx.Architecture.Tests`, 2-line header; reuse `RepositoryLayout` and `File.ReadAllText(Path.Combine(RepositoryLayout.Root, ...))`; model on `OmnichannelRulesBoundaryTests` and `PushOutcomeBatchingStructureTests`):
    - `PushDeliveryPolicy_IsAPureStaticDomainPolicy`: the `Nx.Domain` assembly (`RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain")`) has `Nx.Domain.Push.PushDeliveryPolicy` that is abstract+sealed, exposes public static `Decide` and `NextDelay`, and no public static method returns `Task`/`ValueTask` or takes a `CancellationToken` or `TimeProvider`.
    - `Dispatcher_DelegatesTheDecisionToTheDomainPolicy`: `PushDispatcher.cs` contains `PushDeliveryPolicy.Decide(` and none of `PushRetryPolicy`, `bool accepted`, `bool retry`, `bool rejected`, `"retries_exhausted"`, `"rejected"`, `"all_tokens_invalid"`, `"no_device"`, `"provider_disabled"`.
    - `Satellite_HasNoLocalRetryPolicyOrOutcomeEnum`: `satellites/Nx.FCM/Delivery/PushRetryPolicy.cs` does not exist; no `.cs` file under `satellites/Nx.FCM` (excluding `bin`/`obj`) contains `enum PushOutcome` or `PushRetryPolicy`.
    - `PushSql_DerivesBudgetAndCodesFromTheDomain`: `PushSql.cs` does not contain `attempts >= 5`, none of the quoted literals `'retries_exhausted'`, `'stale_claim'`, `'expired'`; it contains `PushDeliveryFailureCodes.RetriesExhausted`, `PushDeliveryFailureCodes.StaleClaim`, `PushDeliveryFailureCodes.Expired`, `attempts >= $3::int`; `PostgresPushDeliveryStore.cs` contains `PushDeliveryPolicy.MaxAttempts`.
    - `Port_HasOneRecoveryMethod_AndWorkerCallsItOnce`: `typeof(IPushDeliveryStore).GetMethods()` contains `RecoverPushJobsAsync` and neither `ReleaseStaleClaimsAsync` nor `ExpireStalePushJobsAsync`; the body of `ProcessOrganizationAsync` in `PushWorker.cs` (slice from `ProcessOrganizationAsync(` to the next `private async`) contains `RecoverPushJobsAsync(` once and `ClaimPushJobsAsync(` once and does not contain `ReleaseStaleClaims` or `ExpireStale`.
    The executor must temporarily reintroduce one violation per test (for example the `attempts >= 5` literal, a `PushRetryPolicy.cs` file, a second recovery call in the worker) to see the test fail, then revert.

## Constraints

- Follow `csharp-aot`, `do-not-do`, `review-gates`, `testing`, `nalix-core` (satellite and server layering): 2-line PPN Systems Apache-2.0 header on every new file, explicit types (no `var`), `this.` on instance members, no `Nx`-prefixed type names, never abbreviate Organization, hand-written SQL as `const string` with bound parameters, no reflection, no new package references, AOT-safe (the policy is plain static code).
- Fail closed on tenancy: `ReleaseStaleClaims` and `ExpireStalePushJobs` keep `organization_id = $1` in their predicates and keep running under `OrganizationDbSession` with forced row-level security; `RecoverPushJobsAsync` uses exactly one session for both statements. The global read `PushSql.ListOrganizationIds` and its allowlist entry are untouched.
- Behaviour is identical: same outcome state, failure code, due time and invalidated ids for every input of `DispatchAsync`; same SQL semantics (budget 5, same codes, release before expire); the worker still logs `PushJobsExpired` only for a positive expired count. The only intended difference is one fewer tenant session per organization per sweep.
- Push payloads never contain message text: do not touch `PushPayloadBuilder`, `PushMessage`, the senders' request bodies or any logging that currently carries only ids, enums and fingerprints. Keep `MentionPushPayloadTests` and the existing privacy tests passing unedited.
- The plausible wrong fix for C: merging release and expire into one SQL statement with two CTEs. Both CTEs see the same snapshot, so a just-released row could never be expired in the same pass and the order of effects would change; keep two statements in one session. The plausible wrong fix for A: leaving `PushOutcome` in the satellite and giving the Domain policy booleans or strings; the policy must take the Domain enum so the decision table is testable without the satellite assembly. Do not interpolate `PushDeliveryPolicy.MaxAttempts` into the SQL (not a `const string`); bind it as a parameter.
- Do not add per-file line-count caps or pins (owner decision, prompt 215); the new architecture tests assert structure only.
- Sidecar stays limited to its three endpoint groups: this prompt does not touch `satellites/Nx.Sidecar`; `SidecarWebhookStructureTests.Sidecar_MapsOnlyTheThreeAllowedSurfaces` must keep passing unedited.
- No migration, packet, contract or golden-manifest change; `WireProtocol.Version` stays 1. If an index or schema change looks necessary, stop and file a blocker issue (the next free migration number would be `0024`).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `PushDeliveryPolicyTests` passes, including `Decide_RetryAtFifthAttempt_FailsAsRetriesExhausted` (`State == Failed`, `FailureCode == "retries_exhausted"`, `RetryDelay == null`) and the theory `Decide_RetryOnly_SchedulesTheBackoffForTheAttemptCount` with 10 s / 60 s / 300 s / 1800 s.
- [ ] `PushWorkerResilienceTests.ProcessOrganization_RecoversThenClaims_OncePerCall` asserts `store.Calls == ["recover", "claim", "record"]` and `ProcessOrganization_IdleOrganization_UsesExactlyTwoStoreCalls` asserts `["recover", "claim"]` (previously `["release", "expire", "claim"]`).
- [ ] `DispatcherTests` (existing and the two new tests) and `ProviderTests` (minus the moved test) pass with only the `PushOutcome` to `PushDeviceOutcome` rename applied to existing assertions.
- [ ] `PushDeliveryPolicyStructureTests` (all five cases) passes, and each case fails when its violation is temporarily reintroduced; `PushOutcomeBatchingStructureTests`, `SidecarWebhookStructureTests`, `SatelliteHotPathStructureTests`, `DeadCodeGuardTests`, `LayerDependencyTests` pass unedited.
- [ ] `git grep -n -E "PushRetryPolicy|enum PushOutcome|ReleaseStaleClaimsAsync|ExpireStalePushJobsAsync|attempts >= 5" -- server satellites tests` returns nothing.
- [ ] `SqlTenantIsolationGuardTests` and `SqlSmokeCatalogTests` pass with `ReleaseStaleClaims` / `ExpireStalePushJobs` still scoped by `organization_id`; the Testcontainers tests in step 17 compile (they run only in CI).
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Domain/Nx.Domain.csproj -c Release
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~PushDeliveryPolicyTests|FullyQualifiedName~SqlTenantIsolationGuardTests|FullyQualifiedName~SqlSmokeCatalogTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(Executors have no Docker: `Postgres*IntegrationTests` are compiled but only run in CI.)

## Out of scope

- Any change to `satellites/Nx.Sidecar` (already structurally locked; per-event inbound staging is the shared `IInboundEventStore` contract used by Zalo too).
- A global "organizations with due push work" read to skip idle organizations in the sweep (needs a new allowlisted global statement and possibly an index, migration `0024`; separate prompt after `EXPLAIN` on a real database).
- `PushDeviceService.RegisterAsync` upsert-plus-trim merge (user-initiated, rare path), `FanOutMessage` and the outbox producer (already one statement), and any `server/Nx.*` retention, compliance or audit storage code (owned by prompt 278).
- Anything under `client/` or `app/Nx.Shell` (owned by prompt 279); push payload content, provider request bodies, device registration packets, contracts or the golden manifest.
