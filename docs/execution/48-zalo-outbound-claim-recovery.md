# 48 — Recover stranded Zalo outbound jobs and connector commands: claim lease, reclaim sweep, per-job fault barrier

> **Type:** fix
> **Scope:** `server/omnichannel` persistence (outbound job + connector command claim lifecycle) and `satellites/Nx.Connector.Zalo` outbound sender; one migration
> **Depends on:** none to start, but **prompt 32 is running and will merge first**. It edits `ZaloOutboundSender.cs`, `ZaloCommandProcessor.cs`, `ZaloConnectorSupervisor.cs`, `Logging.cs`, `IOmnichannelStore.cs` and `OmnichannelSql.cs`, which this prompt also edits. Cut the branch from `origin/master` only after 32 is merged if possible; otherwise follow "Step 0" below. Parallel-safe with 47 except for the migration number (see Migration).
> **Branch:** `fix/48-zalo-outbound-claim-recovery`
> **Migration:** one new file `server/Nx.Infrastructure/Migrations/Scripts/<NNNN>_omni_outbound_claim_lease.sql`. At execution time run `git fetch origin master && git ls-tree --name-only origin/master server/Nx.Infrastructure/Migrations/Scripts/` and `git ls-remote origin "refs/heads/*/[0-9]*-*"`, then take the **next free number, never lower than `0011`** (`0010_audit_log_targets.sql` exists on `origin/master`). Prompt 47 may also add a migration; whichever merges second renumbers its file (rename only, the content is independent).
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/<NNNN>_omni_outbound_claim_lease.sql` (new)
> - `server/Nx.Abstractions/Persistence/IOmnichannelStore.cs` (add four methods, nothing else)
> - `server/Nx.Domain/Omnichannel/OutboundReclaimResult.cs` (new)
> - `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs` (claim, fail and four new statements only)
> - `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore.Outbound.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore.Commands.cs`
> - `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs`
> - `satellites/Nx.Connector.Zalo/Commands/ZaloCommandProcessor.cs` (one call at the top of `ProcessOrganizationAsync` only)
> - `satellites/Nx.Connector.Zalo/Internal/Logging.cs` (new log messages only)
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs` (implement the four new methods)
> - `tests/server/Nx.Application.Tests/OmnichannelClaimRecoveryStoreIntegrationTests.cs` (new)
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundSenderTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMessageActionTests.cs` (only the `QueueJob`-style helper that stubs `ClaimOutboundJobsAsync`, see Task 7)
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundRecoveryTests.cs` (new)
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs` (amendment 1: add the new migration to the expected list only)
> - `docs/execution/48-zalo-outbound-claim-recovery.md`

## Context

An agent reply to a Zalo customer is an `omni_outbound_job` row. The Zalo connector claims a batch by flipping rows from `state = 1` to `state = 2` and then sends them one by one. Nothing ever returns a `state = 2` row to `1` or to the terminal failed state if the connector stops mid-batch, so those replies stay "sending" forever: never delivered, never marked failed, and the agent gets no signal. The same shape exists for `omni_connector_command` (`state = 2` running). This prompt adds a lease, a recovery sweep with bounded attempts that ends in a visible failed send, a fencing check so a reclaimed job is never also sent by the original loop, and a per-job fault barrier in the sender. Locked rules: PostgreSQL via Npgsql with hand-written SQL, `organization_id` in every query, Native AOT, no new wire packets, no HTTP, satellites talk to the host only through PostgreSQL (`AGENTS.md`, skill `omnichannel`).

### Delivery guarantee chosen (read before coding)

- **Plain-text and image replies (`kind = 1`, user-visible): at-most-once across a crash.** Once the sender has recorded `send_started_at` for a job and the process then dies or hangs, nobody can know whether Zalo accepted the message. The recovery sweep therefore does **not** resend it: it fails it with `last_error = 'send_outcome_unknown'` and sets the message `delivery_state = 3` (failed), which the agent already sees through the existing `trg_omni_message_delivery_notify` realtime path. A human can resend; a duplicate to a customer is worse than a visible failed bubble. Residual: a failed bubble may in rare cases have been delivered.
- **Claimed but never started (`send_started_at IS NULL`): safe to requeue**, because no provider call happened. Requeue is bounded by attempts.
- **Recall (`kind = 2`) and reaction (`kind = 3`): at-least-once**, because both are idempotent on the provider side; stale ones are requeued even after `send_started_at`, bounded by attempts.
- Pre-existing behaviour that this prompt does NOT change: after a caught `ZaloApiException` / `HttpRequestException` / `TimeoutException` / `IOException` the sender already retries a send with backoff (`ZaloOutboundSender.cs:199-209`), which is at-least-once for those cases. Leave it.

## Findings

All facts were read from `origin/master` at `351741f` with `git show origin/master:<path>`. Nothing was compiled or run. Lines will have moved after prompt 32 merges: re-derive every line, follow the code.

1. Verified: `OmnichannelSql.ClaimOutboundJobs` sets `state = 2, attempts = attempts + 1, updated_at = now()` and only selects `state = 1` (`server/Nx.Infrastructure/Persistence/OmnichannelSql.cs:301-317`). No statement ever selects `state = 2` rows to release them (`git grep -n "state = 2" origin/master -- server` shows only the two claims).
2. Verified: table `omni_outbound_job` has columns `state` (1 pending, 2 sending, 3 sent, 4 failed), `attempts`, `due_at`, `last_error`, `updated_at`; there is no `claimed_at` (`server/Nx.Infrastructure/Migrations/Scripts/0002_omnichannel.sql:164-188`, `kind`/`reaction`/`requested_by_member_id` added in `0009_omnichannel_message_actions.sql:49-52`). Forced RLS is on (`0002`:342-348), so a migration must not run row-level DML (no backfill `UPDATE`; it would fail closed without `nx.organization_id`).
3. Verified: the sender claims up to `ClaimLimit = 20` and delivers them sequentially with a minimum gap per account; `MaxAttempts = 4`, retry delays 30 s / 2 min / 10 min (`satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs:31-34,73-97`).
4. Verified: `DeliverAsync` and `DeliverActionAsync` catch only `ZaloApiException` and `HttpRequestException or TimeoutException or IOException` (`ZaloOutboundSender.cs:199-209,249-258`). Any other exception (for example `NpgsqlException` from `GetOutboundDispatchAsync`, `InvalidOperationException`, `OperationCanceledException` while `WaitForSlotAsync` delays at line 229/169) escapes `ProcessAccountAsync`, abandoning every remaining job of the batch in `state = 2`. The `finally` there only releases the per-account semaphore (`ZaloOutboundSender.cs:93-96`).
5. Verified: `ProcessAccountAsync` is invoked from the notification handler and the periodic sweep (`satellites/Nx.Connector.Zalo/Runtime/ZaloConnectorSupervisor.cs:86-103,165`); `PeriodicSweepAsync` already swallows non-cancellation exceptions and logs `SweepFailed` (`ZaloConnectorSupervisor.cs:110-125`). The sweep interval defaults to 30 s (`ZaloConnectorOptions.cs:33`).
6. Verified: `FailOutboundJob` either sets `state = 4` (permanent) or `state = 1` with a new `due_at` (retry) and returns `message_id, state, kind`; the store then runs `MarkMessageFailed` (`delivery_state = 3`) only for a permanent failure of a `kind = 1` job (`OmnichannelSql.cs:413-428`, `PostgresOmnichannelStore.Outbound.cs:175-225`). `trg_omni_message_delivery_notify` fires `AFTER UPDATE OF delivery_state ON omni_message` (`0004_omnichannel_realtime.sql:57-58`), so agents are notified through the existing relay with no new wire contract.
7. Verified: `CompleteOutboundJob` has no `state` predicate, so a late completion after a sweep failed the job still records the truth (`sent`) (`OmnichannelSql.cs:389-394`). Keep that.
8. Verified: connector commands: `ClaimConnectorCommands` sets `state = 2` for `state = 1 AND expires_at > now()` rows (`OmnichannelSql.cs:666-682`); `omni_connector_command` has `expires_at NOT NULL` and states 1 pending, 2 running, 3 succeeded, 4 failed, 5 expired, 6 cancelled (`0002_omnichannel.sql:188-203`, `ConnectorCommandState.cs`). `ZaloCommandProcessor.HandleSafelyAsync` already has a fault barrier, but on shutdown it deliberately leaves the command "running" with the comment "the command stays running and expires" (`ZaloCommandProcessor.cs:114`), and nothing implements that expiry: no statement moves `state = 2` or an expired `state = 1` row to `5`. `trg_omni_connector_command_result_notify` fires on `UPDATE OF state, result` (`0002`:285-288), so waiters wake when a sweep expires a command. The result JSON shape is `ConnectorCommandResultPayload(Status, ...)` with `"status":"expired"` used by the processor itself (`ZaloCommandProcessor.cs:144`).
9. Verified: existing sender tests stub the store with NSubstitute and `QueueJob` makes `ClaimOutboundJobsAsync` return the job on **every** call (`tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundSenderTests.cs:170-190`, `ZaloMessageActionTests.cs:209`). Consequence: do not add a "claim again until empty" loop to `ProcessAccountAsync` (the tests would never terminate), and a new store method returning `Task<bool>` would be auto-stubbed to `false` by NSubstitute, so those helpers must stub it to `true` (Task 7).
10. Verified: every SQL constant of an `*Sql` class must contain `organization_id` or be allowlisted (`tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs:25-60`). All new statements below are tenant scoped, so no allowlist entry is added.
11. Verified: `InMemoryOmnichannelStore` implements `IOmnichannelStore` and has `ClaimOutboundJobsAsync` (`tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:360`), `FailOutboundJobAsync` (515), `ClaimConnectorCommandsAsync` (705); it must compile with the four new interface methods.
12. Suspected (confirm in Step 0): prompt 32 renames or restructures `DeliverAsync` (reason-less send guard) and the `FailAsync` helper, and may add a `catch` for session-expired. Expected files changed by 32 that overlap: `ZaloOutboundSender.cs`, `ZaloCommandProcessor.cs`, `ZaloConnectorSupervisor.cs`, `Logging.cs` (new `EventId`s: take the next free one, `5220` or higher), `IOmnichannelStore.cs`, `OmnichannelSql.cs`, `PostgresOmnichannelStore.Accounts.cs` (not edited here). 32 declares no migration.

## Tasks

**Step 0 (always):** `git fetch origin master`. Re-read `ZaloOutboundSender.cs`, `ZaloCommandProcessor.cs`, `OmnichannelSql.cs` claim/fail statements, `IOmnichannelStore.cs` from `origin/master`. If prompt 32 is not merged yet, build on the branch from the current `origin/master` and, before the final push, run `git fetch origin master && git merge origin/master`, resolve conflicts keeping both sides, re-run Verification. If the fact in a Finding is no longer true (for example `DeliverAsync` was removed), stop and open a `blocked` issue instead of improvising.

1. **Migration** `<NNNN>_omni_outbound_claim_lease.sql` (idempotent, header comment in the style of `0009`, no DML):
   ```sql
   ALTER TABLE omni_outbound_job
       ADD COLUMN IF NOT EXISTS claimed_at       timestamptz NULL,
       ADD COLUMN IF NOT EXISTS send_started_at timestamptz NULL;

   CREATE INDEX IF NOT EXISTS ix_omni_outbound_job_claimed
       ON omni_outbound_job (organization_id, channel_account_id, claimed_at)
       WHERE state = 2;
   ```
   Rows already in `state = 2` have `claimed_at IS NULL`; every sweep predicate below uses `COALESCE(claimed_at, updated_at)`. Do not touch `omni_connector_command` (its `expires_at` is the lease).

2. **Domain type.** New `server/Nx.Domain/Omnichannel/OutboundReclaimResult.cs`: `public readonly record struct OutboundReclaimResult(int Requeued, int Failed);` with XML docs and the 2-line PPN Systems header.

3. **Port.** Add to `IOmnichannelStore` (XML docs stating the guarantee in the Context section):
   - `Task<bool> MarkOutboundSendStartedAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);` returns `true` only when this call moved a job that is still `state = 2` and had `send_started_at IS NULL`. It is the fencing token: `false` means the job was reclaimed, finished or already started elsewhere and the caller must not send.
   - `Task ReleaseUnstartedOutboundJobsAsync(OrganizationId organizationId, IReadOnlyCollection<Guid> jobIds, CancellationToken ct = default);` returns jobs that were claimed but never started to `state = 1` and refunds the attempt.
   - `Task<OutboundReclaimResult> ReclaimStaleOutboundJobsAsync(OrganizationId organizationId, Guid channelAccountId, TimeSpan claimLease, TimeSpan sendLease, int maxAttempts, CancellationToken ct = default);`
   - `Task<int> ExpireStaleConnectorCommandsAsync(OrganizationId organizationId, ChannelKind kind, TimeSpan grace, CancellationToken ct = default);`

4. **SQL** in `OmnichannelSql.cs` (all `organization_id`-scoped, `$n` positional like the rest of the file):
   - Change `ClaimOutboundJobs`: in the `SET` add `claimed_at = now(), send_started_at = NULL`.
   - Change `FailOutboundJob`: in the `SET` add `claimed_at = NULL, send_started_at = NULL` (a retry returns to pending as a fresh job).
   - New `MarkOutboundSendStarted`: `UPDATE omni_outbound_job SET send_started_at = now(), updated_at = now() WHERE organization_id = $1 AND id = $2 AND state = 2 AND send_started_at IS NULL RETURNING id;`
   - New `ReleaseUnstartedOutboundJobs`: `UPDATE omni_outbound_job SET state = 1, claimed_at = NULL, attempts = GREATEST(attempts - 1, 0), updated_at = now() WHERE organization_id = $1 AND state = 2 AND send_started_at IS NULL AND id = ANY($2);`
   - New `RequeueStaleOutboundJobs` (`$1` org, `$2` channel account, `$3` claim lease seconds, `$4` send lease seconds, `$5` max attempts): `UPDATE omni_outbound_job SET state = 1, claimed_at = NULL, send_started_at = NULL, due_at = now(), last_error = 'lease_expired', updated_at = now() WHERE organization_id = $1 AND channel_account_id = $2 AND state = 2 AND attempts < $5 AND ((send_started_at IS NULL AND COALESCE(claimed_at, updated_at) <= now() - make_interval(secs => $3)) OR (send_started_at IS NOT NULL AND kind IN (2, 3) AND send_started_at <= now() - make_interval(secs => $4))) RETURNING id;`
   - New `FailStaleOutboundJobs` (same parameters, run **after** the requeue in the same transaction so only the remainder is left): `UPDATE omni_outbound_job SET state = 4, last_error = CASE WHEN send_started_at IS NOT NULL THEN 'send_outcome_unknown' ELSE 'claim_expired' END, updated_at = now() WHERE organization_id = $1 AND channel_account_id = $2 AND state = 2 AND ((send_started_at IS NULL AND COALESCE(claimed_at, updated_at) <= now() - make_interval(secs => $3)) OR (send_started_at IS NOT NULL AND send_started_at <= now() - make_interval(secs => $4))) RETURNING message_id, kind;`
   - New `MarkMessagesFailed`: `UPDATE omni_message SET delivery_state = 3 WHERE organization_id = $1 AND id = ANY($2) AND delivery_state <> 2;`
   - New `ExpireStaleConnectorCommands` (`$1` org, `$2` channel kind, `$3` grace seconds): `UPDATE omni_connector_command SET state = 5, result = '{"status":"expired"}'::jsonb, updated_at = now() WHERE organization_id = $1 AND channel_kind = $2 AND state IN (1, 2) AND expires_at <= now() - make_interval(secs => $3) RETURNING id;`
   Pass durations as `double` seconds and the id array as `Guid[]`. Parameters are added with the file's existing `Add(cmd, value)` helper.

5. **Store implementation** in `PostgresOmnichannelStore.Outbound.cs` and `.Commands.cs`, each method in one `OrganizationDbSession` transaction (`OpenAsync(_dataSource, organizationId, ct)` ... `CommitAsync`), as the neighbouring methods do. `ReclaimStaleOutboundJobsAsync`: run `RequeueStaleOutboundJobs`, then `FailStaleOutboundJobs`; collect `message_id` of rows with `kind = 1` (`OutboundJobKind.Send`) and run `MarkMessagesFailed` for them; return the counts. Validate arguments (`ArgumentOutOfRangeException` for non-positive `maxAttempts`, negative leases). `MarkOutboundSendStartedAsync` returns `scalar is not null`. Mirror all four methods in `InMemoryOmnichannelStore` with the same semantics using its existing lock and clock (leases of `TimeSpan.Zero` must treat every claimed row as stale).

6. **Sender** `ZaloOutboundSender.cs` (re-derive names after 32):
   - Constants: `ClaimLease = TimeSpan.FromMinutes(15)` (a 20-job batch at the minimum gap plus provider timeouts stays well below this; it only delays crash recovery), `SendLease = TimeSpan.FromMinutes(10)` (longer than any provider/HTTP timeout, so an in-flight send is never judged lost while still running). `MaxAttempts` stays 4 and is passed to the store.
   - At the top of `ProcessAccountAsync`, inside the existing semaphore and before the claim, call `_store.ReclaimStaleOutboundJobsAsync(organizationId, channelAccountId, ClaimLease, SendLease, MaxAttempts, ct)` and log counts when non-zero (new log message with counts only).
   - Wrap the batch: `List<OutboundJobRecord> unfinished = [.. jobs];` and `try { ... foreach job { await this.DeliverGuardedAsync(...); unfinished.Remove(job); } } finally { if (unfinished.Count > 0) { try { await _store.ReleaseUnstartedOutboundJobsAsync(organizationId, [.. unfinished.Select(static j => j.Id)], CancellationToken.None); } catch (Exception ex) when (ex is not OperationCanceledException) { log, no rethrow } } }`. This covers `GetChannelAccountAsync` throwing, shutdown, and anything else after a claim. Jobs whose send already started are not touched by the release statement (it requires `send_started_at IS NULL`); they fall to the lease sweep.
   - `DeliverGuardedAsync(organizationId, account, job, ct)`: creates a `sealed class DeliveryProgress { public bool SendStarted; }`, calls `DeliverAsync` / `DeliverActionAsync` with it, and catches `Exception ex when (ex is not OperationCanceledException || !ct.IsCancellationRequested)` (an `OperationCanceledException` raised because `ct` was cancelled must propagate after the `finally` above). On catch: log `OutboundJobFaulted(jobId, ex.GetType().Name)` (type name only, never `ex.Message`, never message body, thread id or phone), then `FailAsync(organizationId, job, "internal_error", retryable: !progress.SendStarted, ct)` inside its own try/catch that logs and swallows a store failure (the lease sweep recovers it). A failure after the provider call started is never retried automatically (at-most-once).
   - In `DeliverAsync` and `DeliverActionAsync`, immediately before the provider call and after `WaitForSlotAsync`, call `bool owned = await _store.MarkOutboundSendStartedAsync(organizationId, job.Id, ct)`; if `false`, log `claim_lost`, return without sending and without failing; if `true`, set `progress.SendStarted = true`. Keep the existing four-exception catches and the `ZaloApiException` / transport retry behaviour untouched.
   - Existing `FailAsync` keeps its signature; it clears the lease columns through the changed `FailOutboundJob` SQL.

7. **Command expiry.** In `ZaloCommandProcessor.ProcessOrganizationAsync` add one call before the claim: `await _store.ExpireStaleConnectorCommandsAsync(organizationId, ChannelKind.ZaloPersonal, TimeSpan.FromSeconds(60), ct)`; log the count when non-zero with a new `Logging` message (`EventId` next free at execution time, `5220` or higher; `LoggerMessage` source generation like the rest of the file). Update the comment at `ZaloCommandProcessor.cs:114` to say the sweep now expires it.

8. **Fix existing tests** that break because `MarkOutboundSendStartedAsync` returns `false` from an unconfigured substitute: in `ZaloOutboundSenderTests` (the `QueueJob` helper and the constructor) and in `ZaloMessageActionTests` (the helpers around the `ClaimOutboundJobsAsync` stubs) add `_ = _store.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);`. Existing assertions must pass unchanged.

9. **New unit tests** `tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundRecoveryTests.cs` (same NSubstitute style as `ZaloOutboundSenderTests`; names exact):
   - `UnexpectedException_FailsOnlyThatJob_AndDeliversTheRest`: two claimed jobs; `SendTextAsync` throws `InvalidOperationException` for the first. Expect `FailOutboundJobAsync(org, job1.Id, "internal_error", null, ...)` (send started, so no retry) and `CompleteOutboundJobAsync` for job 2.
   - `StoreFailureBeforeSend_RequeuesTheJobForRetry`: `GetOutboundDispatchAsync` throws `InvalidOperationException` before the send starts. Expect `FailOutboundJobAsync(org, job.Id, "internal_error", <retryAt not null>, ...)`.
   - `Cancellation_ReleasesUnstartedJobs_AndRethrows`: cancel the token while the first job waits in `WaitForSlotAsync` (use `FakeTimeProvider` with a non-zero min interval); expect `ReleaseUnstartedOutboundJobsAsync(org, <ids of all claimed jobs>, CancellationToken.None-equivalent)` and `OperationCanceledException` out of `ProcessAccountAsync`; no `SendTextAsync` call.
   - `ClaimLost_SkipsSend_WithoutFailing`: `MarkOutboundSendStartedAsync` returns `false`; expect no `SendTextAsync`, no `FailOutboundJobAsync`, no `CompleteOutboundJobAsync`.
   - `ProcessAccount_CallsReclaimBeforeClaim`: `Received.InOrder` of `ReclaimStaleOutboundJobsAsync(org, account, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(10), 4, ...)` then `ClaimOutboundJobsAsync`.

10. **New integration test** `tests/server/Nx.Application.Tests/OmnichannelClaimRecoveryStoreIntegrationTests.cs`, `[Trait("Category", "Integration")]`, same Testcontainers PostgreSQL setup, `nx_runtime` role and seeding helpers as `PostgresOmnichannelStoreIntegrationTests.cs` (copy the pattern; do not edit that file). Pass `TimeSpan.Zero` as the leases so no time travel is needed. Exact names:
    - `StaleClaimedJob_NeverStarted_IsRequeued_AndClaimableAgain` (attempts increments to 1 on first claim, reclaim sets `state = 1`, `last_error = 'lease_expired'`, second claim returns the same job with `attempts = 2`).
    - `StaleClaimedJob_AtMaxAttempts_FailsAsClaimExpired_AndMessageIsFailed` (`maxAttempts = 1`; job `state = 4`, `last_error = 'claim_expired'`, message `DeliveryState.Failed`).
    - `StaleStartedSend_FailsAsSendOutcomeUnknown_AndIsNeverRequeued` (call `MarkOutboundSendStartedAsync` first; `maxAttempts = 10`; job `state = 4`, `last_error = 'send_outcome_unknown'`, message `DeliveryState.Failed`).
    - `StaleStartedRecallAndReaction_AreRequeued_NotFailed` (jobs of kind recall and react).
    - `MarkOutboundSendStarted_IsFenced` (second call returns `false`; returns `false` after reclaim; returns `false` for another organization's job id).
    - `FreshClaim_IsNotReclaimed_WithRealLeases` (leases of 15 and 10 minutes: result `(0, 0)`).
    - `ReleaseUnstarted_RefundsAttempt_AndIgnoresStartedJobs`.
    - `LateCompletion_AfterSweepFailed_RecordsTheSend` (sweep fails a started send, then `CompleteOutboundJobAsync` flips it to `Sent`).
    - `Reclaim_IsIsolatedByOrganization` (org B's stale job is untouched when reclaiming for org A).
    - `ExpireStaleConnectorCommands_ExpiresRunningAndOverduePending_OnlyForOwnOrganization` (state 5, result status `expired`; unexpired and other-org rows untouched; grace respected).
    Also run `SqlTenantIsolationGuardTests` unchanged; it must still pass.

## Constraints

- Skills to load: `omnichannel`, `csharp-aot`, `do-not-do`, `testing`, `review-gates`, `identity-and-deployment` (RLS/org isolation).
- Every new SQL statement filters on `organization_id`; the sweep takes the organization and channel account from the caller, never from a row it read without that filter. Fail closed under forced RLS.
- Never log or persist message text, contact names or phone numbers; log job ids, counts, exception **type names** and fixed reason codes only. `last_error` values are the fixed codes above.
- AOT: no reflection, no new serializer; `Guid[]` / `double` parameters only. Explicit types (no `var`), `this.` on instance members where the file already does, 2-line PPN Systems header on new files, `LoggerMessage` source-generated logging, no `Nx`/`Nalix` type prefixes.
- Add no wire packet, opcode, contract field or HTTP endpoint; `wire-manifest.v1.txt` stays untouched.
- The most plausible wrong fixes: (a) sweeping every `state = 2` row back to pending, which makes a crashed process resend customer messages (duplicates); (b) a sweep with no fencing, which lets the original loop and a re-claim both send; (c) a `catch (Exception)` that also swallows `OperationCanceledException` from shutdown; (d) putting the lease on `updated_at` only, which other writers touch; (e) editing `Zalo.Net` behaviour or the retry schedule.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A job claimed and never started whose lease expired is returned to `state = 1` with `last_error = 'lease_expired'` and is claimable again; after `maxAttempts` claims it becomes `state = 4` with `last_error = 'claim_expired'` and its message `delivery_state = 3` (`...StoreIntegrationTests.StaleClaimedJob_NeverStarted_IsRequeued_AndClaimableAgain`, `StaleClaimedJob_AtMaxAttempts_FailsAsClaimExpired_AndMessageIsFailed`).
- [ ] A `kind = 1` job with `send_started_at` set whose send lease expired becomes `state = 4`, `last_error = 'send_outcome_unknown'`, message `delivery_state = 3`, and is never requeued (`StaleStartedSend_FailsAsSendOutcomeUnknown_AndIsNeverRequeued`); kind 2 and 3 are requeued instead (`StaleStartedRecallAndReaction_AreRequeued_NotFailed`).
- [ ] `MarkOutboundSendStartedAsync` returns `true` exactly once per claim and `false` after a reclaim or for another organization (`MarkOutboundSendStarted_IsFenced`), and the sender sends nothing when it returns `false` (`ZaloOutboundRecoveryTests.ClaimLost_SkipsSend_WithoutFailing`).
- [ ] An `InvalidOperationException` thrown while sending job 1 of two fails only job 1 with `internal_error` and still completes job 2 (`UnexpectedException_FailsOnlyThatJob_AndDeliversTheRest`); cancellation mid-batch releases unstarted jobs and rethrows (`Cancellation_ReleasesUnstartedJobs_AndRethrows`).
- [ ] Stale `omni_connector_command` rows in state 1 or 2 past `expires_at` plus grace become `state = 5` with `{"status":"expired"}` for the caller's organization only (`ExpireStaleConnectorCommands_...`).
- [ ] Every pre-existing test in `ZaloOutboundSenderTests`, `ZaloMessageActionTests`, `PostgresOmnichannelStoreIntegrationTests`, `OmnichannelMessageActionStoreIntegrationTests` and `SqlTenantIsolationGuardTests` still passes with no assertion weakened.
- [ ] The migration file number is the lowest free one at or above `0011` at execution time, applies to an empty database and re-applies (idempotent) without error.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.
- [ ] PR body states the guarantee (at-most-once for user-visible sends across a crash, at-least-once for recall/react) in two sentences, lists which lines of 32's changes were merged around, and links no message content.

## Verification

```pwsh
# Run sequentially. Never run dotnet build/test in parallel; target .csproj files directly.
$p = '-p:EnableSourceLink=false', '-p:EnableSourceControlManagerQueries=false'
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release @p
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release @p
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal @p
```

The integration tests need Docker (Testcontainers PostgreSQL). If Docker is unavailable in the execution environment, run the unit tests, state it in the PR, and do not mark the integration items done.

## Out of scope

- Messenger outbound (`satellites/Nx.Connector.Messenger`), push outbox (`PushSql.ReleaseStaleClaims` already exists), `omni_inbound_event` claim recovery (separate concern; not audited here).
- Any change to the retry delays, `MaxAttempts`, per-account rate limiting, `Zalo.Net`, account health / re-login (prompt 32), or client UI. No new "failed, may have been delivered" client string: the existing failed-delivery bubble is reused.
- A host-side watchdog or a separate recovery process; the connector's existing 30 s sweep is the trigger. Jobs of an account no process manages are not swept (they are also never claimed today).
- Wire contracts, `wire-manifest.v1.txt`, `Startup.cs` / `Program.cs`, `Directory.Packages.props`.

## Coordinator amendment 1 (issue #80)

`tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs` is added to Declared paths for one purpose only: add the new migration's embedded resource name to the expected list (and a const), exactly as migration 0010 did. Do not change any other assertion in that file. If any other test hard-codes the migration list or the latest migration number, the same one-line addition is allowed there and must be listed in the PR body.
