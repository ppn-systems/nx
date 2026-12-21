# 351 — Fix the intermittent Nx.UI.Tests hang on Windows CI after prompt 348

> **Type:** fix (tests / client concurrency)
> **Scope:** find and remove the cause of an intermittent hang in `Nx.UI.Tests` on `windows-latest`, which most likely comes from code or tests added by prompt 348 (PR #458). No wire, schema or server change.
> **Depends on:** 348 (merged)
> **Declared paths:**
> - `app/Nx.Shell/Services/ConversationHistorySessionService.cs`
> - `ui/Nx.UI.ViewModels/Workspace/ConversationHistoryViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs`
> - `tests/app/Nx.UI.Tests/Session/ConversationHistorySessionServiceTests.cs`
> - `tests/app/Nx.UI.Tests/ConversationHistoryViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/RoomStatePrependedRowsTests.cs`
> - `tests/app/Nx.UI.Tests/ConversationHistoryStripHeadlessTests.cs`
> - `tests/app/Nx.UI.Tests/ChannelMentionPopupHeadlessTests.cs`

## Context

- The `Build & Test (windows-latest)` job of PR #459 (prompt 350, server-only diff) hung twice inside `Nx.UI.Tests`: job 156596115105, run 50744350769. Every other test project passed. The log stops after `Test run for ...Nx.UI.Tests.dll`, and the job was cancelled about 15 minutes later.
- Master CI on 055810c6, which already includes 348, passed on Windows once, so the hang is intermittent.
- Blocker issue: #460.
- Prompt 348 added code with timing behaviour:
  - finish-event buffering with a 60 s timeout;
  - a bounded recheck (3 attempts, 2 s apart);
  - a 30 s client cooldown;
  - `TaskCompletionSource` waits;
  - a lock in `ConversationHistorySessionService`;
  - Avalonia headless tests.
- Usual causes of such a hang:
  - a test that waits on real time instead of a `FakeTimeProvider`/injected `TimeProvider`;
  - a `TaskCompletionSource` created without `TaskCreationOptions.RunContinuationsAsynchronously`, whose continuation then runs inline under the lock;
  - sync-over-async (`.Result`/`.Wait()`/`GetAwaiter().GetResult()`) on the headless UI dispatcher;
  - a headless test that never pumps the dispatcher.

## Tasks

1. Reproduce:
   - Run `Nx.UI.Tests` with `--blame-hang --blame-hang-timeout 60s` several times (at least 5).
   - Also run the 348 test classes in a loop (e.g. 30 times with `--filter`).
   - Record what hangs. Linux may not reproduce it, so also review the code for the patterns above.
2. Fix the root cause inside Declared paths:
   - every wait uses the injected `TimeProvider` (`FakeTimeProvider` in tests);
   - every `TaskCompletionSource` uses `RunContinuationsAsynchronously`;
   - no continuation runs user callbacks while holding `_gate`;
   - no sync-over-async;
   - headless tests follow the existing headless pattern in the project.
   Do not "fix" it by adding timeouts that hide a deadlock, and never skip, disable or weaken a test.
3. Add a regression test where the cause allows one, for example a test that completes a finish event from another thread while a fetch is being tracked and asserts no deadlock within a bounded wait.

## Constraints

- No new analyzer suppressions, defaulted parameters or convenience overloads.
- Keep 348 behaviour unchanged: 60 s finish timeout, 3×2 s recheck, 30 s cooldown, and early-finish handling.
- No line-count pins.

## Definition of done

- [ ] The root cause is named in the PR body, with file:line.
- [ ] Nx.UI.Tests passes locally 5 times in a row with `--blame-hang`.
- [ ] CI passes on both OS jobs. If Windows still hangs, read the hang dump or blame output from the CI artifacts and continue.
- [ ] Close issue #460 with a link to the PR after CI is green.

## Verification

```bash
for i in 1 2 3 4 5; do dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --blame-hang --blame-hang-timeout 60s || break; done
```

## Out of scope

- CI workflow changes, timeouts in workflows, and anything in other test projects.
