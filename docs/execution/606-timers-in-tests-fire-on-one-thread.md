# 606 — A timer in a view-model test fires on the test's thread

> **Type:** test
> **Scope:** tests in `Nx.UI.Tests` where a fake clock makes a timer's callback run beside the test
> **Depends on:** nothing. Start from `origin/master`.
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/606-timers-in-tests-fire-on-one-thread.md`

## Findings

1. CI on Windows failed once in `RoomFirstLoadPushTests.ExpiredDuringFailedLoad_DoesNotStay` with `ObjectDisposedException` from `DeadlineTimer.Cancel` ← `Rearm` ← `RoomTimelines.Retrack` ← `RoomOpener.SelectAsync`, on a change that touches none of that code.
2. Cause, by reading: `DeadlineTimer.WaitAsync` awaits `Task.Delay(..).ConfigureAwait(false)`. When the test calls `FakeTimeProvider.Advance`, the test's thread has a synchronization context, so the continuation goes to a pool thread. There `SynchronousUIDispatcher.Post` runs the action inline, on the pool thread, and `Rearm` runs beside the test's own `Rearm`: one disposes the token source that the other cancels.
3. In the app the dispatcher posts to the UI thread, so all of it runs there and there is no fault. `DeadlineTimer` stays as it is.
4. The fixtures for this exist: `SingleThreadFact`/`SingleThreadTheory`, `SingleThreadContext` and `SingleThreadUIDispatcher` (a post from another thread waits until the test awaits). `RoomFirstLoadPushTests` runs on a `SingleThreadContext` already but still passes a `SynchronousUIDispatcher`.

## Decided

1. `RoomFirstLoadPushTests` uses `SingleThreadUIDispatcher`. Where a test relied on the callback having run, it awaits a real condition, not a fixed delay. A test whose subject is a timer that fires during a load must still have it fire during the load: assert that, do not lose it.
2. Look at the other classes that use both `SynchronousUIDispatcher` and `FakeTimeProvider.Advance` (about 30) and change the ones where a callback of a timer in the code under test can run beside the test's thread. Decide each by what the code under test does after its wait, not by the name of the class. Tests that run on the headless UI thread with a dispatcher that posts there are fine. List in the PR which were changed and which were left, with the reason in a few words.
3. No production change, no retry, no longer wait and no catch in a test, and no assertion made weaker.

## Definition of done

- A temporary delay (not committed) between `Cancel` and `Dispose` of `DeadlineTimer.Cancel`, 20 runs of the class: failures before and after, in the PR. After: none.
- The same probe over the whole UI test project once: any class that fails with it is fixed or explained.
- The UI test project passes with the number of tests unchanged.

## Constraints

Prompts 588, 601, 603 and 604 are open and add tests in the same project; keep the edits small.

## Verification

`dotnet test` on `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

- `DeadlineTimer` and any other production code.
- Test classes without a fake clock.
