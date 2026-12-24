# 577 — Two workspace tests no longer depend on timing

> **Type:** test (client)
> **Scope:** two tests that fail now and then in full runs of `Nx.UI.Tests`
> **Depends on:** nothing. Prompts 571 to 576 run at the same time and do not touch these files.
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/Timeline/ForwardCurrentMessageTests.cs`
> - `tests/app/Nx.UI.Tests/Omnichannel/WaitingReplyTests.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageTimelineViewModel.cs` (only if task 2 finds a fault of the app)
> - `docs/execution/577-two-tests-no-longer-race.md`

## Findings (origin/master b7a881ab)

Each failed once in full runs by the executor of prompt 574 on Linux and passed when run again.

1. `ForwardCurrentMessageTests.OwnDisappearingMessageAlreadyEnded_OpensNoDialogAndSendsNothingToTheCustomer`: "Sequence contains no matching element" in `Harness.Entry`, called by `OpenShare`. By reading: `Time.Advance(5 min)` also fires the `DeadlineTimer` of the timeline, whose `Task.Delay` continues on the thread pool and drops the ended row. Whether the row is still there when the test looks it up is luck. The test wants the case where a member acts on a row that is still on the screen.
2. `WaitingReplyTests.ChangeThatArrivesBeforeTheReplyOfAPictureSend_KeepsThePictureJustSent(Failed, Alert)`: `Assert.Same` on the picture bytes, with equal content but another array. Not traced. Suspect: the pushed row has no bytes yet, so the timeline starts to download the picture, and that download ends before or after the reply (`MessageTimelineViewModel.cs:348`, `TimelineRowIntake.cs:179`).

## Tasks

1. Test 1: make the order certain, for example by taking the row before the clock moves, or by letting the sweep finish first where the test is about that. Look at the other tests of the class that advance the clock for the same luck.
2. Test 2: find out who replaces the bytes. If a finished download replaces a picture that the row already holds, the app does needless work and may redraw the picture: fix it there with a test that fails every time without the fix. If it is only the order in the test, make the order certain.
3. Say in the PR which it was, with the evidence.

## Definition of done

- Both failures were provoked on purpose before the change (for example with a held continuation or a delayed download) and cannot happen after it.
- No assertion is weaker than before; no sleep and no retry in a test.
- Both classes run 100 times in a row under CPU load without a failure; give the numbers.

## Constraints

A change to the app is allowed only for a fault you proved. `[SingleThreadFact]` and `[SingleThreadTheory]` exist for tests with background work.

## Verification

Build and test `tests/app/Nx.UI.Tests`, then `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

`SingleInstanceTests` (prompt 576), other tests, a rework of the test harness.
