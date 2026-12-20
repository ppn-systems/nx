# 261 — Make the Zalo connector supervisor sweep tests deterministic (fix the `ReadNoAccountsAtAll` Windows flake)

> **Coordinator decisions (binding):**
> - Nx is in the dev phase. This prompt changes **no production behaviour**: no wire contract, no schema (no migration), `WireProtocol.Version` stays `1`, no golden manifest change.
> - Never rebase: merge `origin/master` into the branch. Branch name: `test/261-zalo-supervisor-sweep-determinism`.
> - The executor has no Docker: run only the `.csproj` commands below (the declared test projects need none for these classes; state in the PR body that no Testcontainers test was run).
> - Never skip a test, never raise a timeout, never loosen or delete an assertion. Never write the abbreviation "Org" (write "Organization"). No `Nx` prefix on new C# type names.
> - Never add a per-file line-count pin or cap. The new guard is structural only.

> **Type:** test
> **Scope:** `tests/satellites/Nx.Connector.Zalo.Tests`, `tests/architecture` (test determinism plus one structural guard)
> **Depends on:** none
> **Declared paths:**
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloConnectorSupervisorTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ZaloSupervisorTestDeterminismTests.cs`
>
> No production file is declared. If a deterministic signal truly cannot be obtained without a production seam, that case is a blocker issue (do not edit production code); list it in the PR body instead of editing.

## Context

`ZaloConnectorSupervisorTests.Sweep_ManagedAccounts_ReadNoAccountsAtAll` failed once on `Build & Test (windows-latest)` for PR #344 and passed on re-run. The test starts an account runtime with one sweep, clears the `IChannelAccountStore` substitute's recorded calls, sweeps again and asserts that the second sweep read no accounts. The runtime started by the first sweep keeps running on a background thread-pool task and itself reads the account store, so whether its read lands before or after `ClearReceivedCalls()` depends on scheduling: a test race, not a production bug. This prompt removes the race with an explicit "runtime is listening and the pumps are idle" barrier, hardens the sibling tests of the same class that share the pattern, and adds a structural guard so the pattern cannot return. It follows prompts 193, 199 and 203 (deterministic signals instead of timing).

## Findings

All paths are on `origin/master` (e2ef6944).

- Verified (root cause): `ZaloConnectorSupervisorTests.cs:135-152` (`Sweep_ManagedAccounts_ReadNoAccountsAtAll`) runs `SweepAsync`, asserts `IsManaged`, calls `_accounts.ClearReceivedCalls()` (`:144`), sweeps again, then asserts `DidNotReceiveWithAnyArgs().ListChannelAccountsAsync` and `.GetChannelAccountAsync` (`:148-149`). There is no barrier between the first sweep and `ClearReceivedCalls()`.
- Verified: `ZaloRuntimeRegistry.StartAsync` calls `runtime.Start()` and returns (`satellites/Nx.Connector.Zalo/Runtime/ZaloRuntimeRegistry.cs:98-103`); `ZaloAccountRuntime.Start` only schedules `Task.Run(() => this.RunAsync(...))` (`satellites/Nx.Connector.Zalo/Runtime/ZaloAccountRuntime.cs:96`). So `SweepAsync` returns while `RunAsync` is still starting.
- Verified: that background `RunAsync` calls `_services.Accounts.GetChannelAccountAsync` via `LoadProxyAsync` (`ZaloAccountRuntime.cs:129` calling `:211-219`), with `_services.Accounts` being the same `_accounts` substitute (`ZaloConnectorSupervisorTests.cs:33,53`). If that call lands after `ClearReceivedCalls()` the `DidNotReceive...GetChannelAccountAsync` assertion fails; on a slow or contended Windows runner it does. The assertion is `:148-149`; the flake is "recorded after the clear", so the failure message names `GetChannelAccountAsync`.
- Verified: the last awaited step before the listener blocks is `client.RunWithReconnectAsync(...)` (`ZaloAccountRuntime.cs:157`); after `LoadMaterialAsync` (`:123`), `LoadProxyAsync` (`:129`), `PersistRefreshedMaterialAsync` (`:137`; a no-op here because the session material's `SecretKey` is unchanged) and `SetChannelAccountStateAsync` (`:148`), and with `_backfill == false` (the supervisor passes `false`, `ZaloConnectorSupervisor.cs:184`) no further account-store call is made. The test stub already hooks that call: `_client.RunWithReconnectAsync(...).Returns(call => Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>()))` (`ZaloConnectorSupervisorTests.cs:83-84`). That `Returns` callback is the deterministic "runtime reached steady state" signal.
- Verified: the sweep also signals a per-account pump (`ZaloConnectorSupervisor.cs:134-137`, `AccountPassPump.Signal`, `satellites/Nx.Satellites.Runtime/AccountPassPump.cs:38-62`) that runs `ZaloOutboundSender.ProcessAccountAsync` on a `Task.Run` (`AccountPassPump.cs:58`). That pass reads `IOutboundJobStore` and only reads `IChannelAccountStore.GetChannelAccountAsync` when jobs were claimed (`ZaloOutboundSender.cs:129`); the test returns no jobs. The pump is background work too: `Dispatcher.WhenIdleAsync()` (`ZaloConnectorSupervisor.cs:80`, `AccountPassPump.cs:65-77`) is the existing barrier, already used by `ZaloConnectorConcurrencyTests.cs:116,139,167,215`.
- Verified (sibling 1, same race family, weaker symptom): `Sweep_UnmanagedActiveAccount_IsStarted_AndItsJobsAreNotFailedByTheDrain` (`ZaloConnectorSupervisorTests.cs:116-132`) asserts `DidNotReceive FailOutboundJobAsync/FailOutboundJobsAsync` immediately after the sweep, while the signalled pump may not have run yet; it can pass without ever observing the pump, so it is not currently locking what its name claims. It needs the same barrier before the negative assertions.
- Verified (sibling 2): `Sweep_UnmanagedAccountLoggedOut_FailsItsPendingJobs_AndStartsNothing` (`:95-114`) and `Sweep_ManyUnmanagedAccountsOfOneOrganization_ListsOrganizationOnce` (`:154-172`) start no runtime (`FailPendingAsync` is awaited inside the sweep, `ZaloConnectorSupervisor.cs:189`) and have no background work on the account store; they are deterministic and need no barrier.
- Verified (cleanup hazard): both tests that start a runtime call `_registry.StopAllAsync(...)` only as their last line (`:131`, `:151`, after the assertions). If an assertion throws, the runtime and its infinite `Task.Delay` are left running; `Dispose()` (`:87-93`) disposes `_supervisor`, `_registry`, `_protector`, `_client` but never stops runtimes. Move that cleanup into a `DisposeAsync` so a failing assertion cannot leak a runtime into later tests on the same runner.
- Verified: `xunit` is `2.9.3` (`Directory.Packages.props:77`), so `IAsyncLifetime` is `Task InitializeAsync()` / `Task DisposeAsync()`. The class currently implements only `IDisposable` (`ZaloConnectorSupervisorTests.cs:28`). No `Task.Delay` or `Thread.Sleep` with a finite time exists in the file today (only the infinite one at `:84`).
- Verified: other `ClearReceivedCalls` users in the project (`ZaloCommandProcessorTests.cs:117`, `ZaloOutboundSenderTests.cs:330`, `ZaloOutboundRecoveryTests.cs:89`) call it on substitutes that have no background runtime attached in the same test; they are not part of this race and are out of scope.
- Suspected: none beyond the above. Check before editing: run `grep -n "SetChannelAccountStateAsync\|GetChannelAccountAsync" satellites/Nx.Connector.Zalo/Runtime/ZaloAccountRuntime.cs` and confirm no account-store read happens after `RunWithReconnectAsync` is entered (the read at `PersistRefreshedMaterialAsync` happens before it and returns early). If a read can happen after it, report a blocker; do not weaken the assertion.

## Tasks

1. In `tests/satellites/Nx.Connector.Zalo.Tests/ZaloConnectorSupervisorTests.cs`, add a barrier. Add `using` lines only if needed.
   - Add `private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);` (hang guard only, same value as `ZaloRuntimeRegistryTests.cs:26`; never used to "let things settle").
   - Add `private TaskCompletionSource _listening = NewListeningSignal();` with `private static TaskCompletionSource NewListeningSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);`.
   - Change the `_client.RunWithReconnectAsync(...)` stub (`:83-84`) to `Returns(call => { _ = _listening.TrySetResult(); return Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>()); })`.
   - Add `private async Task WaitUntilSettledAsync()` that does `await _listening.Task.WaitAsync(s_wait).ConfigureAwait(true);` then `await _supervisor.Dispatcher.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);`. Document in a one-line comment that the first await proves the background runtime finished its account-store reads and the second proves the signalled pump pass has finished.
2. Fix `Sweep_ManagedAccounts_ReadNoAccountsAtAll`: after the first `SweepAsync` and `Assert.True(_registry.IsManaged(_account))`, `await this.WaitUntilSettledAsync()` **before** `_accounts.ClearReceivedCalls()`; after the second `SweepAsync`, `await _supervisor.Dispatcher.WhenIdleAsync().WaitAsync(s_wait)` again, then the two unchanged `DidNotReceiveWithAnyArgs` assertions (keep them exactly: `ListChannelAccountsAsync(default, default)` and `GetChannelAccountAsync(default, default, default)`).
3. Fix sibling `Sweep_UnmanagedActiveAccount_IsStarted_AndItsJobsAreNotFailedByTheDrain`: `await this.WaitUntilSettledAsync()` between the sweep and the `Assert.True(IsManaged)` / `DidNotReceive Fail...` assertions, so the drain pump has really run before "not failed" is asserted. Additionally assert that the pump did run: `_ = _jobs.Received().ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>());` (this is what makes the negative assertions meaningful).
4. Implement `IAsyncLifetime` on `ZaloConnectorSupervisorTests` next to `IDisposable` (keep `Dispose()` for the sync resources): `InitializeAsync` returns `Task.CompletedTask`; `DisposeAsync` does `await _registry.StopAllAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);`. Delete the two trailing `await _registry.StopAllAsync(TimeSpan.FromSeconds(15))` lines from the two tests (cleanup now runs even when an assertion fails). xunit runs `DisposeAsync` before `Dispose`, so the registry is stopped before `_registry.Dispose()`.
5. Create `tests/architecture/Nx.Architecture.Tests/ZaloSupervisorTestDeterminismTests.cs` (2-line PPN Systems Apache-2.0 header, namespace `Nx.Architecture.Tests`, `public sealed class ZaloSupervisorTestDeterminismTests`, read the file text with `File.ReadAllText(Path.Combine(RepositoryLayout.Root, "tests/satellites/Nx.Connector.Zalo.Tests/ZaloConnectorSupervisorTests.cs"))` like `SatelliteSweepStructureTests.cs:10-13`). Structural facts only, no size assertions:
   - `SupervisorTests_NeverSleepOnTheRealClock`: the text matches no `Thread.Sleep(` and no `Task.Delay(` whose first argument is not `Timeout.InfiniteTimeSpan` (regex `Task\.Delay\(\s*(?!Timeout\.InfiniteTimeSpan)`), so a finite real-time wait cannot be reintroduced.
   - `SupervisorTests_ClearReceivedCalls_IsAlwaysPrecededByTheSettleBarrier`: for every index of `ClearReceivedCalls(` in the text, the closest preceding occurrence of `WaitUntilSettledAsync(` exists and lies after the closest preceding `SweepAsync(`; i.e. each clear is preceded by a barrier that is after the sweep that started the runtime. Fail with a message naming the offset when violated.
   - `SupervisorTests_StopRuntimesInAsyncDispose`: the text contains `IAsyncLifetime` and, inside the `DisposeAsync` method body, `StopAllAsync(`; and contains no `StopAllAsync(` outside that method.
   Assert with `StringComparison.Ordinal` where a string is searched. Prove the guards bite: mentally mutate (remove the barrier line) and confirm the second fact fails; note this check in the PR body.
6. Stress the fix locally, sequentially, 30 consecutive runs of the supervisor class (command in Verification) with all passing; also run it once with `DOTNET_gcServer=0 DOTNET_TieredPGO=0` is not required. Paste the loop's pass count into the PR body. On the pre-fix test the flake rate is low, so the run is a regression check, not proof; the structural guard from task 5 is the lock.

## Constraints

- Skills: `testing` (xUnit, deterministic tests, no real-time waits), `do-not-do`, `review-gates`, `csharp-aot` (explicit types, no `var`, `this.` on instance members and `_field` naming as already used in the file — match the surrounding file, which uses `_field` for private fields and `this.` for methods called on the instance; do not reformat unrelated code).
- The plausible wrong fix is `await Task.Delay(100)` (or any longer sleep) before `ClearReceivedCalls()`, or retrying/raising a timeout. That only shrinks the window on Linux and still flakes on a loaded `windows-latest` runner; the barrier must be a signal (`TaskCompletionSource` completed by the stub, plus `Dispatcher.WhenIdleAsync()`), never elapsed time. A second wrong fix is dropping the `GetChannelAccountAsync` assertion or filtering it to only the call count of the second sweep: the test exists to prove a sweep of already managed accounts reads no account rows, which `RestoreRuntimesAsync` guarantees via `_registry.IsManaged` (`ZaloConnectorSupervisor.cs:153`) and must stay asserted in full.
- Do not change `ZaloConnectorSupervisor`, `ZaloRuntimeRegistry`, `ZaloAccountRuntime`, `AccountPassPump` or `ZaloOutboundSender`: the race is in the test (the production sweep is correct, it reads no accounts for managed ones).
- Do not touch `ZaloConnectorConcurrencyTests.cs` or the other `ClearReceivedCalls` users listed in Findings; they are not on this race.
- Never introduce `FakeTimeProvider.Advance` as a way to "let the runtime run": the runtime does not wait on the fake clock on this path.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] In `Sweep_ManagedAccounts_ReadNoAccountsAtAll` the two negative assertions (`ListChannelAccountsAsync` and `GetChannelAccountAsync` received no calls) are still present, unchanged in meaning, and are preceded by `WaitUntilSettledAsync()` before `ClearReceivedCalls()` and by `Dispatcher.WhenIdleAsync()` after the second sweep.
- [ ] `Sweep_UnmanagedActiveAccount_IsStarted_AndItsJobsAreNotFailedByTheDrain` waits for the barrier and asserts `ClaimOutboundJobsAsync(_organization, _account, ...)` was received before asserting `FailOutboundJobAsync` / `FailOutboundJobsAsync` were not.
- [ ] `ZaloConnectorSupervisorTests` implements `IAsyncLifetime`; `StopAllAsync` appears only in `DisposeAsync`.
- [ ] `ZaloConnectorSupervisorTests.cs` contains no `Thread.Sleep(` and no `Task.Delay(` other than `Task.Delay(Timeout.InfiniteTimeSpan, ...)`.
- [ ] `ZaloSupervisorTestDeterminismTests.SupervisorTests_NeverSleepOnTheRealClock`, `.SupervisorTests_ClearReceivedCalls_IsAlwaysPrecededByTheSettleBarrier` and `.SupervisorTests_StopRuntimesInAsyncDispose` pass, and do not assert any file size or line count.
- [ ] The supervisor class passes 30 consecutive runs; the PR body states the pass count and that no Testcontainers test was run.
- [ ] No file outside `Declared paths` changed (`git diff --name-only origin/master` lists exactly the two declared paths).
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~ZaloConnectorSupervisorTests" --verbosity minimal
# Loop (30 runs, stop on first failure):
for ($i = 1; $i -le 30; $i++) { dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~ZaloConnectorSupervisorTests" --verbosity minimal; if ($LASTEXITCODE -ne 0) { break } }
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~ZaloConnectorConcurrencyTests|FullyQualifiedName~ZaloRuntimeRegistryTests" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any production change in `satellites/Nx.Connector.Zalo` or `satellites/Nx.Satellites.Runtime`; the sweep, registry, runtime and pump are correct.
- Other flaky or `ClearReceivedCalls`-using tests in `tests/satellites/**` (`ZaloCommandProcessorTests`, `ZaloOutboundSenderTests`, `ZaloOutboundRecoveryTests`) and `tests/satellites/Nx.Connector.Messenger*`: a separate survey if CI shows them failing.
- Adding a project-wide analyzer or arch rule banning `ClearReceivedCalls`, or any file-size/line-count guard.
- Retrying failed CI jobs, `xunit` retry attributes, or changing CI workflow files.
