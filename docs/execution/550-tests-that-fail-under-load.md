# 550 — Client tests that fail by chance: find them under load and end them

> **Type:** test (test code; production code only as task 3 allows)
> **Scope:** `Nx.UI.Tests`, `Nx.Socket.Tests`, `Nx.Socket.Sessions.Tests`, `Nx.Web.Tests`
> **Depends on:** 549 (merged)
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/`
> - `tests/socket/`
> - `tests/wasm/Nx.Web.Tests/`
> - `.agents/skills/testing/SKILL.md` (only if a rule there is wrong or a short one is missing)
> - `docs/execution/550-tests-that-fail-under-load.md`

## Findings (master 4a435a34)

1. **`RoomMuteCoordinatorTests.Rearm_ExpiryBeyondOneDay_ClampsToOneDayThenRearms`** failed on the Windows job of 2026-12-24 02:36 UTC and in 1 of 3 local runs of the reviewer of #719 (`Expected: 1, Actual: 0`). Verified by reading: `DeadlineTimer.WaitAsync` arms the next timer before it runs `due()`, on purpose (its summary says why). The test waits for the second and third timer and then asserts `Store.Expire.Count` at once, so it can go on before `ExpireMutes` has run. `Tick_WithTwoEnds_…` in the same class waits for both signals and is right. The third step of the failing test waits for `Changed`, which comes after the count, and is right too.
2. The same class of failure keeps coming back one test at a time: of the 30 most recent failed CI runs, most `Nx.UI.Tests` failures were timing in the test, each fixed alone after it cost a run (`AnnouncementTests`, `MemberDirectoryServiceTests`, `SaveFailureTests`, `WorkspaceCrossAreaBehaviourTests`, `RoomFirstLoadPushTests`, `PhotoViewerOwnRoomTests`, `MemberNameTests`). CI runners have few cores; a developer machine rarely shows it.

## Tasks

1. Fix finding 1 by waiting for the signal the assertion is about.
2. Search for more before CI does. Build once, then run each of the four test projects many times with the processors taken away from it (for example a process affinity of one or two cores together with a busy process beside it; `Nx.UI.Tests` at least 15 runs, the others at least 10). Do not run two `dotnet` commands at once; the busy process must not be one. Also read the tests that use `SignalingTimeProvider`, `CountSignal` or `FakeTimeProvider`, for an assertion about something that happens after the awaited signal.
3. For each failure find the cause and fix it in the test: wait for the signal that the asserted state follows. If the cause is a real defect in production code, do not hide it in the test: open a `blocked` issue with the evidence and the files a fix needs, and deliver the rest.

## Definition of done

- [ ] Finding 1 is shown (for example by delaying the `post` callback of the test rig) and gone.
- [ ] The PR text has a table: each test that failed under load, how often, its cause, what was changed. A run with no failure is a valid result and is stated with the number of runs and the load.
- [ ] After the fixes, the same runs under the same load pass, with their number stated.
- [ ] No test is skipped, deleted, retried or loosened, no timeout is raised to hide a race, and no `Task.Delay` or sleep is added.

## Constraints

- Test doubles stay where they are; no new test framework or package.
- A test that waits for "nothing happened" needs a positive signal that the work is over, or it proves nothing; say so where you find one, and fix it when the signal exists.
- Keep the diff to tests that failed or that are shown by reading to have the fault. No tidying.

## Verification

The four projects and `Nx.Architecture.Tests` as `AGENTS.md` says, plus the repeated runs above.

## Out of scope

Server and satellite tests, tests that need Docker, and the two decode paths named in the review of #719 (`ThumbnailImage`, `AvatarBadgeControl`) unless a run under load fails there.

## Amendment (2026-12-24, coordinator)

The third item of the Definition of done, the same number of runs under the same load after the fixes, is replaced: each of the four projects runs at least once after the fix, and the PR states the number of runs done. Reason: the baseline runs under load reproduced no failure, so repeating them shows nothing about the fix; the fix is shown by delaying the expiry step.
