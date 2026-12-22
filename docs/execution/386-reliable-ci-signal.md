# 386 — Remove a racing test and a gap in CI change detection

> **Type:** fix
> **Scope:** tests, ci
> **Depends on:** none
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/Omnichannel/ChannelFriendRequestModalViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/Rooms/RoomMuteCoordinatorTests.cs` and one new file in `tests/app/Nx.UI.Tests/Fixtures/`: only to share `SignalingTimeProvider` and `CountSignal`
> - `tests/satellites/Nx.Satellites.Runtime.Tests/ConnectorRunLoopTests.cs`: only if task 2 finds the same race
> - `.github/workflows/ci.yml`

## Context

Master's CI was red once on Windows although the code was right, and one kind of file name makes CI skip jobs.

## Findings

- Verified: on commit `da352452` (a change of `ci.yml` only) `Poll_StopsOnTerminalStatus_NoFurtherCalls` failed on Windows with `Expected: 3, Actual: 2`.
- Verified: the test advances a fake clock in a loop with `await Task.Yield()` until the command completes. `ChannelFriendRequestPoller.WaitAsync` continues on another thread, so the loop can move the clock past the 90 s window before the third poll. The poller then returns null, as it should. The race is in the test, not in the product.
- Verified: `Poll_WindowElapsed_ShowsExpiredText` in the same file uses the same loop, with a guard count of 200.
- Verified: `SignalingTimeProvider` in `RoomMuteCoordinatorTests.cs` already reports when a timer was created.
- Hypothesis: `ConnectorRunLoopTests` (the loop `while (!run.IsCompleted)` that advances by a budget) has the same race.
- Verified in the review of PR 507: `git diff --name-only` quotes paths with non-ASCII characters, so such a path does not match the patterns anchored with `^` in `Detect changes`, and the Native AOT and Android jobs are skipped.

## Tasks

1. Make both poll tests advance the clock only after the poller has armed its next timer, one interval per timer. No sleep, no retry, no larger guard count.
2. Check the loop in `ConnectorRunLoopTests`. If the outcome can depend on how far the clock ran ahead, fix it the same way; otherwise leave the file and say why in the PR.
3. Turn off path quoting for the `git diff` in `Detect changes`.

## Constraints

- No production code changes. Do not delete, skip or weaken a test.

## Definition of done

- [ ] `Poll_StopsOnTerminalStatus_NoFurtherCalls` still fails when the poller keeps polling after a terminal status, and `Poll_WindowElapsed_ShowsExpiredText` still fails when the window is ignored. The PR says how this was tried.
- [ ] The changed test classes pass 100 times in a row while all cores are busy. The PR shows the command.
- [ ] The classifier's own shell text gives `aot=true` for a server path with Vietnamese characters, and unchanged flags for plain paths.
- [ ] Every `Verification` command exits `0`.

## Verification

```pwsh
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Other tests and other workflows.
