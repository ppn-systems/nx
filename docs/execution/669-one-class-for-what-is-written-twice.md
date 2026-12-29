# 669 — One class for what is written twice

- **Type:** refactor (client)
- **Scope:** three pieces of view-model code written more than once or in the wrong place
- **Depends on:** nothing. 666 to 668 and 670 run at the same time.
- **Declared paths:** `ui/Nx.UI.ViewModels/`, `tests/app/`, and views only where a binding path changes

## Findings

- `RateLimitBannerViewModel` and `RemovedRoomNoticeViewModel` hold the same "show for five seconds" code: a cancellation source, `Restart`, `ClearAfterDelayAsync`.
- `AppShellViewModel` (1093 lines) owns the timer and the time of the last update check, which belong to `AppUpdateViewModel`.
- `SidebarMessageSearchViewModel` and `RoomInChatSearchViewModel` each have their own run of a search: cancel the one before, ask for a page, drop hits removed meanwhile, remember the cursor, tell failure from "nothing found".

## Decided

1. One class shows something for a while and hides it. Look for a third place that does the same (`DeadlineTimer`, other notices) and use it there only if it becomes shorter.
2. The background update check moves to `AppUpdateViewModel`: its timer, its last time, and what is done when the app comes back. `AppShellViewModel` only tells it that the app is in front again and disposes it.
3. The two searches share the run of a page. What differs stays in each: debounce, filters, how a hit is drawn, which sections are searched. If the shared class needs more than two or three hooks, it is the wrong cut: then share less and say so in the PR.
4. Behaviour does not change.

## Definition of done

- Fewer production lines than before, given as a number in the PR body.
- The existing tests of the two searches, the notices and the update check pass unchanged, apart from names. Where a rule of the shared run is tested for one search only, it is tested once on the shared class: a late answer of an older query is dropped; a hit recalled during the search does not come back; a failed further page keeps what is shown.
- Nothing outlives sign-out: timers and searches stop on dispose, with a test.

## Constraints

- No base class for view models that only saves typing: prefer a member object. No new package.

## Verification

`Nx.UI.Tests` in parts, `Nx.Architecture.Tests`.

## Out of scope

Message rows, the shared media panel (670), the local-data code of the shell.
