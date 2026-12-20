# 245 — Fail the pending outbound jobs of a logged-out account in one batched statement

> **Coordinator decisions (binding):**
> - Dev phase: this prompt makes **no** wire contract change and **no** migration/schema change. `WireProtocol.Version` stays `1`.
> - The executor has no Docker: Testcontainers tests (`tests/server/Nx.Application.Tests` integration tests) are built but not run locally; say so in the PR body. CI runs them.
> - Never skip or weaken a test, never raise a timeout or limit, never add a line-count pin/cap (owner decision, prompt 215), never write the abbreviation "Org" (write "Organization"), never prefix a C# type with `Nx`.
> - Do not touch `satellites/Nx.FCM/**`, push files, `server/Nx.Infrastructure/Persistence/Push/**`, or `tests/server/Nx.Application.Tests/SqlSmokeCatalog.cs` (another open PR owns them; the SQL smoke catalog is reflective, so a new constant needs no catalog edit, see Findings).
> - Never rebase: bring in `origin/master` with `git merge origin/master`.

> **Type:** perf
> **Scope:** `satellites/connectors` (outbound sender) and `server/omnichannel persistence` (outbound job store)
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Abstractions/Persistence/Omnichannel/IOutboundJobStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresOutboundJobStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs`
> - `satellites/Nx.Connector.Messenger/Outbound/MessengerOutboundSender.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundSenderTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloConnectorSupervisorTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerOutboundSenderTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerConnectorSupervisorTests.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelOutboundFailGuardStoreIntegrationTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/OutboundFailBatchingStructureTests.cs` (new)

## Context

When a Zalo or Facebook account is logged out (`NeedsRelogin` or `Disabled`), both connector supervisors call `FailPendingAsync` on their outbound sender on every sweep (`ZaloConnectorSupervisor.cs:189`, `MessengerConnectorSupervisor.cs:154`). That method claims up to 20 jobs and then fails them one at a time, and each `FailOutboundJobAsync` opens its own PostgreSQL session and transaction with up to three statements. A backlog of 20 jobs therefore costs about 20 transactions after the claim, and the loop is copy-pasted in both connectors. The same store already fails many jobs in one transaction for stale-claim recovery (`ReclaimStaleOutboundJobsAsync`), so a batched permanent-failure statement is a proven pattern here. This prompt adds one batched port method, makes both senders call it once, and locks the change with a port-level call-count test, a structural test and a store integration test.

## Findings

- Verified: `ZaloOutboundSender.FailPendingAsync` claims `ClaimLimit` (20, `ZaloOutboundSender.cs:34`) jobs, then runs `foreach (OutboundJobRecord job in jobs) { await this.FailAsync(organizationId, job, "account_not_active", false, ct); }` — `ZaloOutboundSender.cs:154-181` (loop at 163-166). `MessengerOutboundSender.FailPendingAsync` is the same code — `MessengerOutboundSender.cs:133-160` (`ClaimLimit` 20 at `MessengerOutboundSender.cs:33`).
- Verified: `FailAsync` is byte-identical in both senders and ends in one `_jobs.FailOutboundJobAsync(organizationId, job.Id, reason, retryAt, ct)` plus a log line — `ZaloOutboundSender.cs:500-510`, `MessengerOutboundSender.cs:434-444`. With `retryable == false` (the only value `FailPendingAsync` passes) `retryAt` is always `null`, so the call is a permanent failure.
- Verified: `PostgresOutboundJobStore.FailOutboundJobAsync` (`PostgresOutboundJobStore.cs:203-256`) opens one `OrganizationDbSession` per call, runs `OmnichannelSql.FailOutboundJob` (`OmnichannelSql.cs:531-541`, guarded by `state = Sending`, `RETURNING message_id, state, kind, part`), then for a permanent Send failure runs `MarkMessageFailed` (`OmnichannelSql.cs:628-632`) and, for an attachment part, `FailDependentTextPartsAsync` (`PostgresOutboundJobStore.cs:248`, helper at 370-381, SQL `OmnichannelSql.cs:590-595`). Recall/reaction jobs never mark a message failed (comment at `PostgresOutboundJobStore.cs:238`).
- Verified: the batched pattern already exists. `ReclaimStaleOutboundJobsAsync` (`PostgresOutboundJobStore.cs:296-366`) fails stale jobs with one `UPDATE ... RETURNING`, collects the Send messages and attachment-part messages, then runs one `OmnichannelSql.MarkMessagesFailed` (`OmnichannelSql.cs:614-618`, `id = ANY($2)`) and one `FailDependentTextPartsAsync` (lines 350-362). `ReleaseUnstartedOutboundJobsAsync` (`PostgresOutboundJobStore.cs:274-291`, SQL `OmnichannelSql.cs:550-554`) is a one-statement `id = ANY($2)` precedent.
- Verified: `IOutboundJobStore` (`IOutboundJobStore.cs:15-81`) has exactly two implementations: `PostgresOutboundJobStore` and the in-memory double `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs` (`FailOutboundJobAsync` at line 878; `ReleaseUnstartedOutboundJobsAsync` at 922 throws `NotSupportedException("Connector-only operation.")`). `git grep -l IOutboundJobStore` lists no other implementer; every other test file uses an NSubstitute substitute.
- Verified: current tests that pin the per-job calls and must be rewritten: `ZaloOutboundSenderTests.FailPending_FailsEveryClaimedJob_WithoutTouchingZalo` (`ZaloOutboundSenderTests.cs:322-337`), `MessengerOutboundSenderTests.FailPending_FailsEveryClaimedJobAndNeverCallsGraph` (`MessengerOutboundSenderTests.cs:368-379`), `ZaloConnectorSupervisorTests.Sweep_UnmanagedAccountLoggedOut_FailsItsPendingJobs_AndStartsNothing` (`ZaloConnectorSupervisorTests.cs:107`), `MessengerConnectorSupervisorTests.Sweep_FailsPendingJobsOfNeedsReloginAccounts` (`MessengerConnectorSupervisorTests.cs:128`).
- Verified: tests that must stay unchanged because they go through `ProcessAccountAsync`, not `FailPendingAsync`: `MessengerPageTokenResolverTests.cs:135` (disabled account via `ProcessAccountAsync`) and every `ZaloOutboundTimeoutTests` / `MessengerOutboundAttachmentTests` / `MessengerOutboundPartsTests` `FailOutboundJobAsync` assertion. `ZaloConnectorSupervisorTests.cs:124` asserts `DidNotReceiveWithAnyArgs().FailOutboundJobAsync` for a managed account; it stays valid and gets a second assertion for the new method.
- Verified: the SQL smoke catalog enumerates every `*Sql` static string field by reflection (`tests/server/Nx.Application.Tests/SqlSmokeCatalog.cs:53-65`) and only needs an explicit parameter-type entry when PostgreSQL cannot infer types (`SqlSmokeCatalog.cs:38-44`). A statement shaped like `ReleaseUnstartedOutboundJobs` (`id = ANY($2)`) and `FailOutboundJob` (`last_error = $3`) needs no entry.
- Verified: log rules. `PendingJobsFailed(channelAccountId, count)` is the existing summary log (`satellites/Nx.Connector.Zalo/Internal/Logging.cs:74-75`); it carries ids and counts only. No message text, names, phone numbers, PSIDs or tokens appear in this path and none may be added.
- Suspected (do not act): `FailAsync` is duplicated across the two senders and could move to `satellites/Nx.Satellites.Runtime`. That is a separate refactor; leave it.

## Tasks

1. **Port.** In `server/Nx.Abstractions/Persistence/Omnichannel/IOutboundJobStore.cs` add, after `FailOutboundJobAsync`:
   `Task FailOutboundJobsAsync(OrganizationId organizationId, IReadOnlyCollection<Guid> jobIds, string errorMessage, CancellationToken ct = default);`
   XML doc: permanently fails every listed job that is still claimed (`Sending`); a job in any other state is left untouched; the message of a failed Send job is marked failed and the dependent text part of a failed attachment part is failed, exactly as `FailOutboundJobAsync` does with `retryAt = null`; empty `jobIds` is a no-op.
2. **SQL.** In `OmnichannelSql.cs`, next to `FailOutboundJob` (line 531), add `internal const string FailOutboundJobs`:
   `UPDATE omni_outbound_job SET state = {OutboundJobStateFailed}, last_error = $3, claimed_at = NULL, send_started_at = NULL, updated_at = now() WHERE organization_id = $1 AND id = ANY($2) AND state = {OutboundJobStateSending} RETURNING message_id, kind, part;` Use the existing `SqlEnumValues`-backed constants (as `FailOutboundJob` does at lines 533 and 539), never numeric literals. Parameters: `$1` organization id, `$2` `Guid[]`, `$3` error text.
3. **Store.** In `PostgresOutboundJobStore.cs` add `FailOutboundJobsAsync`:
   - `ArgumentNullException.ThrowIfNull(jobIds)` and `ArgumentNullException.ThrowIfNull(errorMessage)`; return immediately when `jobIds.Count == 0`.
   - One `OrganizationDbSession.OpenDeferredAsync` (like `ReleaseUnstartedOutboundJobsAsync`, line 274), first command `FailOutboundJobs` via `session.CreateFirstCommand` / `ExecuteFirstReaderAsync`; read `message_id`, `kind`, `part` into `failedSendMessages` and `failedAttachmentMessages` lists with the same rule as `ReclaimStaleOutboundJobsAsync` (lines 336-347: only `OutboundJobKind.Send` jobs; attachment list only when `part == OutboundPart.Attachment`).
   - Then `OmnichannelSql.MarkMessagesFailed` once when `failedSendMessages.Count > 0` and `FailDependentTextPartsAsync` once when `failedAttachmentMessages.Count > 0`, then `CommitAsync`.
   - Extract the "mark messages failed + fail dependent text parts" tail that `ReclaimStaleOutboundJobsAsync` already contains (lines 351-362) into one private static helper and call it from both methods, so the rule lives once. Do not change `ReclaimStaleOutboundJobsAsync` behaviour.
   - Statement count is fixed: at most 3 statements in one transaction regardless of `jobIds.Count`.
4. **In-memory double.** In `InMemoryOmnichannelStore.cs` add `FailOutboundJobsAsync` that, for each id, applies the same effect as `FailOutboundJobAsync(organizationId, id, errorMessage, null, ct)` (reuse its body via a private helper; do not duplicate the `Sending` guard, message marking or dependent-text-part loop).
5. **Senders.** In both `ZaloOutboundSender.cs` and `MessengerOutboundSender.cs` change `FailPendingAsync` so that after `ClaimOutboundJobsAsync` it returns when `jobs.Count == 0`, otherwise makes exactly one call `_jobs.FailOutboundJobsAsync(organizationId, [.. jobs.Select(static j => j.Id)], "account_not_active", ct)` and then logs `PendingJobsFailed(channelAccountId, jobs.Count)`. The method body must contain no loop and no call to `FailAsync` or `FailOutboundJobAsync`. Keep the per-account gate (`_accountGates`) and the `try/finally` unchanged. `FailAsync` stays (still used by `DeliverAsync`).
6. **Behaviour tests (satellites, no Docker).**
   - Rewrite `ZaloOutboundSenderTests.FailPending_FailsEveryClaimedJob_WithoutTouchingZalo` to assert `_jobs.Received(1).FailOutboundJobsAsync(_organization, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(first.Id) && ids.Contains(second.Id)), "account_not_active", Arg.Any<CancellationToken>())`, `_jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default)`, and keep the existing no-Zalo assertions.
   - Add `ZaloOutboundSenderTests.FailPending_WithNoClaimedJobs_MakesNoFailCall` (empty claim result: `FailOutboundJobsAsync` and `FailOutboundJobAsync` both not received).
   - Same two changes in `MessengerOutboundSenderTests` (`FailPending_FailsEveryClaimedJobAndNeverCallsGraph` keeps `Assert.Empty(_handler.Requests)`; add `FailPending_WithNoClaimedJobs_MakesNoFailCall`).
   - In `ZaloConnectorSupervisorTests.cs:107` and `MessengerConnectorSupervisorTests.cs:128` replace the `FailOutboundJobAsync` expectation with `FailOutboundJobsAsync` receiving exactly one call whose id collection contains `job.Id` and whose reason is `"account_not_active"`. In `ZaloConnectorSupervisorTests.cs:124` add `_jobs.DidNotReceiveWithAnyArgs().FailOutboundJobsAsync(default, default!, default!, default)` next to the existing assertion.
7. **Store integration tests (CI only).** In `OmnichannelOutboundFailGuardStoreIntegrationTests.cs` reuse `SeedConversationAsync`, `ReplyAndClaimAsync`, `ScalarAsync` and add:
   - `FailOutboundJobs_OnTwoClaimedJobs_FailsBothJobsAndMessages` (two replies claimed for one account; one call; both jobs state `4` with `last_error = "account_not_active"`; both messages `DeliveryState.Failed`; `claimed_at IS NULL`).
   - `FailOutboundJobs_SkipsJobsThatAreNotClaimed` (one claimed job and one job completed with `CompleteOutboundJobAsync`; the completed job stays state `3` with empty `last_error`, its message stays `DeliveryState.Sent`).
   - `FailOutboundJobs_AsOtherOrganization_IsNoOp` (mirror `FailOutboundJob_AsOtherOrganization_IsNoOp`, lines 148-158: organization B cannot fail organization A's job; state stays `2`).
   - `FailOutboundJobs_WithEmptyIds_IsNoOp` (no exception, nothing changes).
   Do not hard-code a number of statements in these tests.
8. **Structural test.** Create `tests/architecture/Nx.Architecture.Tests/OutboundFailBatchingStructureTests.cs` (namespace `Nx.Architecture.Tests`, 2-line header, use `RepositoryLayout.Root`) with:
   - `OutboundJobStore_ExposesBatchedFailMethod`: via reflection `typeof(Nx.Abstractions.Persistence.Omnichannel.IOutboundJobStore)` has a method `FailOutboundJobsAsync` whose parameters are `(OrganizationId, IReadOnlyCollection<Guid>, string, CancellationToken)`. (If `Nx.Architecture.Tests` does not yet reference the Abstractions assembly, use the same assembly-loading helper the existing tests use, e.g. `OmnichannelPersistenceStructureTests.AssemblyNamed`; do not add a project reference to a new project.)
   - `ConnectorFailPending_DoesNotLoopOverPerJobFailCalls`: for each of the two sender files read the text, extract the body of `FailPendingAsync` (from `public async Task FailPendingAsync` to the matching closing brace by counting braces), and assert it contains `FailOutboundJobsAsync(`, and contains none of `foreach`, `for (`, `FailAsync(`, `FailOutboundJobAsync(`. The failure message names the file.
   - `ConnectorSenders_CallSingleJobFailOnlyThroughFailAsync`: each sender file contains exactly one occurrence of `FailOutboundJobAsync(` (the one inside `FailAsync`), so a new per-job call site cannot be added to the batch path.
   - `PostgresOutboundJobStore_BatchedFailOpensOneSession`: extract the body of `FailOutboundJobsAsync` in `PostgresOutboundJobStore.cs` and assert it contains exactly one `OrganizationDbSession` open call and no `foreach` over `jobIds` and no `for (`.
   No test may pin or cap a file's line count.

## Constraints

- Scope every statement by `organization_id` under the forced-RLS session; the batched UPDATE keeps `organization_id = $1` (`identity-and-deployment`, `do-not-do`). The other-organization test in Task 7 proves it.
- Behaviour must be identical to calling `FailOutboundJobAsync(..., retryAt: null)` for every claimed job, except that the message update uses `MarkMessagesFailed`, which skips a message already in `Sent` state (`OmnichannelSql.cs:617`). This is the safer rule already used by stale-claim recovery; note it in the PR body.
- Do not add a wire packet, contract, opcode or migration. Do not change `FailOutboundJobAsync`, `ReleaseUnstartedOutboundJobsAsync` or any retry/at-most-once semantics (`omnichannel`).
- The plausible wrong fix: looping inside the Postgres store over the existing single-job method, or running the per-job calls with `Task.WhenAll`. That keeps one transaction per job (and breaks the per-account serialization the gate gives); the point is one transaction and a fixed statement count.
- Another wrong fix: deleting the per-job `FailOutboundJobAsync` port method. It is still used by `DeliverAsync` for retry and permanent failures; leave it.
- C# 14 / Native AOT discipline: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, hand-written SQL with parameters only, `const string` SQL, no reflection serializers, no `System.Security.Cryptography` in `server/` (`csharp-aot`).
- Logging: ids and counts only; never log message text, names, phone numbers, PSIDs, tokens or presigned URLs (`do-not-do`).
- Never send to a customer automatically; this path only fails queued jobs and calls neither Zalo nor Graph (`omnichannel`).
- Naming: spell out `Organization`; no `Nx`-prefixed type names (`NamingTests`).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `IOutboundJobStore.FailOutboundJobsAsync(OrganizationId, IReadOnlyCollection<Guid>, string, CancellationToken)` exists and is implemented by `PostgresOutboundJobStore` and `InMemoryOmnichannelStore`; `OmnichannelSql.FailOutboundJobs` exists and uses enum constants, not numeric literals.
- [ ] `ZaloOutboundSender.FailPendingAsync` and `MessengerOutboundSender.FailPendingAsync` make exactly one `FailOutboundJobsAsync` call for a claimed batch of 2 jobs, reason `"account_not_active"`, and zero `FailOutboundJobAsync` calls (tests `ZaloOutboundSenderTests.FailPending_FailsEveryClaimedJob_WithoutTouchingZalo` and `MessengerOutboundSenderTests.FailPending_FailsEveryClaimedJobAndNeverCallsGraph` pass).
- [ ] With no claimed jobs, neither fail method is called (`FailPending_WithNoClaimedJobs_MakesNoFailCall` in both sender test classes pass).
- [ ] The two supervisor tests (`Sweep_UnmanagedAccountLoggedOut_FailsItsPendingJobs_AndStartsNothing`, `Sweep_FailsPendingJobsOfNeedsReloginAccounts`) pass against the batched call.
- [ ] `OutboundFailBatchingStructureTests` passes, and fails if a `foreach`/`for` or a `FailAsync(` / `FailOutboundJobAsync(` call is put back into either `FailPendingAsync`, or if a second `FailOutboundJobAsync(` call site is added to a sender, or if the store method opens a second session or loops over `jobIds`.
- [ ] The four new store integration tests compile; the PR body states they were not run locally (no Docker) and that CI runs them. Existing `FailOutboundJob_*` integration tests are unchanged.
- [ ] `tests/server/Nx.Application.Tests` SQL smoke/tenant-isolation/enum-literal tests (`SqlSmokeCatalog`, `SqlTenantIsolationGuardTests`, `SqlEnumLiteralLintTests`) need no edit because the new statement has `organization_id = $1` and no numeric enum literals; if one of them fails in CI, report it as a blocker, do not edit them.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, and target .csproj files directly:
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~ZaloOutboundSenderTests|FullyQualifiedName~ZaloConnectorSupervisorTests"
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~MessengerOutboundSenderTests|FullyQualifiedName~MessengerConnectorSupervisorTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
```

## Out of scope

- Moving the duplicated `FailAsync` helper or the duplicated `ProcessAccountAsync` shell of the two senders into `Nx.Satellites.Runtime`.
- Batching the per-job `MarkOutboundSendStartedAsync`, `GetOutboundDispatchAsync` and `CompleteOutboundJobAsync` calls in `DeliverAsync` (they sit around a provider call that must stay at-most-once and per-job).
- Any change to `satellites/Nx.FCM`, push stores, wire contracts, migrations, the schema snapshot, or `ClaimLimit`.
- Dead recall plumbing and connector test-double sharing (already handled by earlier prompts).
