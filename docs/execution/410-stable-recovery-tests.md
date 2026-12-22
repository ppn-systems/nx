# 410 — Recovery tests that do not depend on timing, and leftovers of the test cleanup

> **Type:** test
> **Scope:** tests
> **Depends on:** none
> **Declared paths:**
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloRuntimeRecoveryTests.cs`
> - `tests/server/Nx.Host.Tests/**`: only the class of `InboundWorker_PoisonPayload_IsDeadLetteredOnceAndNeverReclaimed` and helpers that only it uses
> - `tests/contracts/Nx.Contracts.Tests/{ChatPresence,ChatMessageAction,ChatReaction,RoomNotifyLevel,AccessTokenAccount}ContractTests.cs`, `MergeContactsWireTests.cs`
> - `tests/wasm/Nx.Web.Tests/CspGuardTests.cs`

## Findings

- Verified: `FailedStatusWrite_DoesNotEndStatusHandling` timed out once in CI (job 157685068450) in a pull request that touches no satellite. The test raises `Reconnecting`, then `Connected`. When the reader fails the degraded write and looks for a newer status before the test has raised the second one, `WaitForStateRetryAsync` of `ZaloAccountRuntime` waits on the fake clock, which this test never moves. In production the clock moves, so the runtime is right and the test is wrong.
- Verified: the same class has `AdvanceUntilAsync` for waits that can end on a retry timer.
- Verified (review of PR #536): the host test about the poison payload failed once in four full runs with Docker. The cause is unknown.
- Verified (same review): `ChatPresenceContractTests` is an empty class; the summaries of the other listed contract tests name checks that no longer exist there.
- Verified (earlier review): the guard for `MarkupString` in `CspGuardTests` has no positive control, so it would also pass if it searched the wrong place.

## Tasks

1. Make the recovery test independent of which side runs first. Check every other wait of the class for the same fault: a wait whose condition can depend on a timer of the fake clock.
2. Find the cause of the poison payload failure by reading and by repeated runs under load. Fix the test when the test is wrong. When the server is wrong, change nothing there and open an issue with the trace.
3. Delete the empty class and correct the summaries.
4. Give the `MarkupString` guard a positive control.

## Constraints

- No longer timeouts, no sleeps, no retry of a test, no skip. No production code.
- The recovery test still fails when a failed status write ends the status handling.

## Definition of done

- [ ] The race of task 1 is shown: with a delay forced between the two statuses the old test times out and the new one passes. The delay is not committed.
- [ ] 50 runs in a row of the recovery class pass while the machine is loaded.
- [ ] Task 2 ends in a fix or in an issue with evidence. "Not reproduced" needs the number of runs and what was read.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`. Say which tests could not run without Docker.

## Verification

```pwsh
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The Zalo runtime and the inbound worker themselves.
