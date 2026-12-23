# 538 — An end that passes while the list is shown is not missed

> **Type:** fix
> **Scope:** client
> **Depends on:** —
> **Declared paths:**
> - `docs/execution/538-deadline-timer-order.md`
> - `ui/Nx.UI.ViewModels/Workspace/AnnouncementsViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/DeadlineTimer.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomMuteCoordinator.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `tests/app/Nx.UI.Tests/**`

## Findings

1. `AnnouncementsViewModel.LoadAsync` calls `Show()` and then `_ends.Rearm()`. `Show()` lists what has not ended at its moment; `Rearm()` asks `NextEnd()`, which ignores everything that has ended at a slightly later moment. An announcement that ends between the two is shown and no timer waits for its end: it stays until the timer of the next end, or of the one-hour maximum, or for good when nothing else runs.
2. `DeadlineTimer.WaitAsync` has the same order after each tick: `due()`, then `Rearm()`.
3. `RoomMuteCoordinator` and `WorkspaceViewModel` rearm after they show as well. Whether a mute can be missed the same way depends on `NextMuteExpiry`; it is not checked yet.
4. In the app the gap is microseconds. In a test it is a race: `AnnouncementTests.AnAnnouncement_ArrivesEndsAndIsWithdrawn_WhileTheAppIsOpen` waits for the banner on the test thread, sees it from inside `Show()`, and advances the clock by an hour before the pool thread has rearmed. It failed that way in CI (expected "Cả tuần", actual "Một giờ").

## Tasks

1. Arm first, show second, in the announcements and in `DeadlineTimer`: an end that passes after the timer was armed fires it, and one that passed before is not shown.
2. Check the mute path. Fix it the same way if it can miss an expiry; if it cannot, say why in the PR and leave it.
3. Do not change the waits, the maximum delay or the spread of 535.

## Definition of done

- A test that fails without the change every time, not sometimes: the clock passes the end from inside the change notification of `Current`, on the thread that shows it, and the announcement is gone afterwards. The same for the tick of `DeadlineTimer` with two ends, and for a mute if task 2 changed it.
- The test of finding 4 stays as it is and is green in 200 consecutive runs under load (for example with all cores busy). Give the numbers before and after.
- No test is skipped, slowed down or given a longer wait.

## Constraints

- Skills: `avalonia-client`, `csharp-conventions`, `testing`.

## Verification

Build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

- Other tests that wait by polling.
