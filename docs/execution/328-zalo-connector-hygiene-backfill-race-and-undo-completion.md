# 328 — Zalo connector hygiene: deterministic backfill-dispose race test and fail-closed undo completion

> **Type:** fix
> **Scope:** `satellites/connector-zalo` (test), `server/omnichannel-friends` (store SQL + in-memory store)
> **Depends on:** none
> **Declared paths:**
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloBackfillCoordinatorTests.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/ChannelFriendRequestSql.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IChannelFriendRequestStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryChannelFriendRequestStore.cs`
> - `tests/server/Nx.Application.Tests/ChannelFriendRequestStoreIntegrationTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloFriendCommandTests.cs`
> - `docs/execution/328-zalo-connector-hygiene-backfill-race-and-undo-completion.md`

## Context

Two small hygiene items on the Zalo connector found by review. (1) `ZaloBackfillCoordinatorTests.Request_RacingDispose_NeverThrowsAndReleasesTheSlot` failed once on Windows CI in an unrelated PR. (2) `ZaloFriendCommandHandler.FinishUndoAsync` discards the result of `CompleteUndoAsync`; if the undo row was expired by the Host sweep while the provider call was in flight, the send row stays `Sent` although the provider withdrew the request. No schema change, no wire change, `WireProtocol.Version` stays 1. In-flight prompt 326 owns `client/`, `ui/`, `app/`, `wasm/`: do not touch them.

## Findings

- Verified: the production coordinator already guards the dispose race. `Request` reads the `_disposed` flag, captures `_cts.Token` inside `try/catch (ObjectDisposedException)` before the CAS, claims the slot with `Interlocked.CompareExchange(ref _current, done.Task, null)`, rechecks `_disposed` after the claim and releases the slot, and `DisposeAsync` sets the flag before it cancels and reads `_current` — `satellites/Nx.Connector.Zalo/Runtime/ZaloBackfillCoordinator.cs:83-119`, `:132-154`. The pass receives the captured `CancellationToken`, never `_cts.Token` (`:117`, `:157`). The earlier "Task.Run lambda reads `_cts.Token`" nit is already fixed; no production change is required for item 1.
- Verified: the test's only failure channels are (a) a 15 s `s_wait` timeout in `WaitAsync` (`ZaloBackfillCoordinatorTests.cs:16`, `:317`, `:322`) over 200 iterations that each block two thread-pool threads on `ManualResetEventSlim.Wait` (`:305-315`), and (b) a process-global `TaskScheduler.UnobservedTaskException` counter forced by `GC.Collect()` (`:289-291`, `:328-330`). xUnit runs test classes of one assembly in parallel, and `ZaloRuntimeRegistryTests` also uses the same global event (`ZaloRuntimeRegistryTests.cs:153-159`), so a faulted task from an unrelated test finalised by this test's `GC.Collect` is counted as this test's failure. This is the most likely cause of the Windows flake. Suspected (confirm while editing): none other.
- Verified: `FinishUndoAsync` is in the connector, not in `Nx.Application`: `satellites/Nx.Connector.Zalo/Commands/ZaloFriendCommandHandler.cs:204-209`. `CompleteUndoAsync` (SQL `ChannelFriendRequestSql.CompleteUndo`, `server/Nx.Infrastructure/Persistence/Omnichannel/ChannelFriendRequestSql.cs:86-96`) moves the send row to `Withdrawn` only inside the CTE chain that starts from an undo row with `status = Pending`; when the Host sweep already moved the undo row to `Failed` with `error_code = 'expired'` (`ExpireStaleAsync`, `IChannelFriendRequestStore.cs:46-52`) the statement changes nothing and returns `false`, leaving the send row `Sent`.
- Verified: the daily cap and cooldown are computed from send rows (a withdrawal "refunds nothing", `IChannelFriendRequestStore.cs:28-30`; the expired row "still counts", `:46-52`). Moving a send row `Sent` -> `Withdrawn` does not change what `TryReserveAsync` counts for this reason; the executor must confirm by reading `ChannelFriendRequestSql` `TryReserve` (cap/cooldown predicates) and keep them untouched.
- Verified (item 3): no remaining bare `"429"` substring classifier exists. `ZaloFriendErrorMap.LooksLikeBlock` already uses `"HTTP 429"` (`ZaloFriendErrorMap.cs:88`), `ZaloConversationMarkerFlusher` uses typed `ZaloApiException { Code: 429 }` / `HttpStatusCode.TooManyRequests` plus an `"HTTP 429"` text (`ZaloConversationMarkerFlusher.cs:38,133,138`), `ZaloBackfillPolicy.Classify` is typed (`:96`), and `Nx.FCM/Providers/ProviderHttp.cs:44` and `MediaDownloadResult.cs:68` compare integer status codes. Item 3 is skipped; add nothing.

## Tasks

1. `ZaloBackfillCoordinatorTests.cs`: rewrite `Request_RacingDispose_NeverThrowsAndReleasesTheSlot` without the global `TaskScheduler.UnobservedTaskException` handler, `GC.Collect`, or `GC.WaitForPendingFinalizers`. Give each racer a small private recording `ILogger` (nested sealed class in the test file) and assert zero entries at `LogLevel.Error` (the `BackfillFailed` event) after every iteration, assert `racer.Current` is `null` or completes without fault within `s_wait`, and assert `racer.Request(...)` returns `false` afterwards. Keep all 200 iterations and the release-the-slot assertion. Replace thread-blocking `ManualResetEventSlim` with a `TaskCompletionSource` start gate (`RunContinuationsAsynchronously`) awaited by both tasks, so no pool thread blocks. No `Thread.Sleep`, `Task.Delay` or wall-clock waits; the `FakeTimeProvider` stays.
2. Same file, add `Request_AfterDispose_ReturnsFalseWithoutStartingAPass` only if no existing test already asserts exactly that (a test around `:282-284` does: reuse it, do not duplicate).
3. `ChannelFriendRequestSql.cs` `CompleteUndo`: change the statement so the send row moves `Sent` -> `Withdrawn` when the undo row is `Pending` OR is `Failed` with `error_code = 'expired'` (all predicates keep `organization_id = $1`; reuse existing parameter slots, add new ones only if needed and update `PostgresChannelFriendRequestStore.CompleteUndoAsync` accordingly — that file is NOT declared; if a parameter change is unavoidable, express the `expired` literal inside the SQL text instead). The undo row itself moves to `Withdrawn` only while it is still `Pending`; an expired undo row keeps its `Failed/expired` status. Return value stays "the send row changed" (`changed > 0`), so a second call returns `false`. Update the `<summary>` on `IChannelFriendRequestStore.CompleteUndoAsync` to document the expired-undo case.
4. `InMemoryChannelFriendRequestStore.CompleteUndoAsync` (`:149-175`): mirror the same rule (undo row `Pending`, or `Failed` with `ErrorCode == "expired"`), still organization-scoped.
5. `ChannelFriendRequestStoreIntegrationTests.cs` (CI-only, Testcontainers): add `CompleteUndo_UndoRowExpiredWhileInFlight_StillWithdrawsTheSendRow` (send row `Sent`, undo row expired via `ExpireStaleAsync`, then `CompleteUndoAsync` returns `true`, send row `Withdrawn`, undo row still `Failed` with `error_code = "expired"`), `CompleteUndo_ExpiredUndoRowOfAnotherOrganization_ChangesNothing` (call with organization B, assert `false` and the send row of organization A still `Sent`), and `CompleteUndo_ExpiredUndo_DoesNotChangeCapOrCooldown` (the `TryReserveAsync` result for the same contact/account before and after is identical).
6. `ZaloFriendCommandTests.cs`: add `Undo_UndoRowExpiredDuringProviderCall_StillReportsWithdrawn` — drive the handler with the in-memory store, expire the undo row after the provider fake is entered, and assert the send row is `Withdrawn` and the connector command result is `"withdrawn"`. The handler itself needs no change; if the file's private store fake (`:598`) blocks this test, switch that test to `InMemoryChannelFriendRequestStore` instead of editing production code.

## Constraints

- `do-not-do`, `testing`, `csharp-aot`, `omnichannel`, `review-gates`. Hand-written SQL only, every statement filtered by `organization_id` (RLS stays forced). Never edit an applied migration; there is no migration in this prompt.
- Wrong fix 1: raising `s_wait`, reducing iterations, adding sleeps/retries, or deleting the unobserved/log assertion. Wrong fix 2: changing the cap/cooldown queries, or marking the send row `Withdrawn` when the provider call failed (`CompleteUndoAsync` is only reached after provider success, `ZaloFriendCommandHandler.cs:158-161`).
- Do not touch `client/`, `ui/`, `app/`, `wasm/`, `tests/app`, `tests/client`, `ContractUsageStructureTests`, or `satellites/Nx.Connector.Zalo` production files (prompt 326 and a clean production race review).
- Explicit types (no `var`), `this.` on instance members, 2-line Apache header, no `Nx` type prefixes. Never add line-count tests.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `ZaloBackfillCoordinatorTests.Request_RacingDispose_NeverThrowsAndReleasesTheSlot` contains no `UnobservedTaskException`, `GC.Collect`, `ManualResetEventSlim`, `Thread.Sleep` or `Task.Delay`, runs 200 iterations, asserts zero error-level log entries per iteration and `Request` returns `false` after dispose; it passes 20 consecutive runs (`dotnet test ... --filter "FullyQualifiedName~Request_RacingDispose"` repeated).
- [ ] `InMemoryChannelFriendRequestStore.CompleteUndoAsync` returns `true` and sets the send row `Withdrawn` for an undo row `Failed` with `ErrorCode == "expired"`, and `false` for a row of another organization.
- [ ] `ZaloFriendCommandTests.Undo_UndoRowExpiredDuringProviderCall_StillReportsWithdrawn` passes.
- [ ] The three new `ChannelFriendRequestStoreIntegrationTests` methods exist (CI-only), with the cap/cooldown assertion comparing `TryReserveAsync` outcomes.
- [ ] `grep -rn '"429"' satellites server --include=*.cs` still returns no substring classifier.
- [ ] All verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName!~Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any change to `ZaloBackfillCoordinator.cs` or `ZaloFriendCommandHandler.cs` production code, new migrations, wire/contract changes, `WireProtocol.Version`.
- Reworking `LooksLikeBlock`'s `"blocked"` / `"rate limit"` text matching, or any 429 handling (item 3 found nothing).
- Anything under `client/`, `ui/`, `app/`, `wasm/`.
