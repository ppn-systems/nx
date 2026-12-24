# 540 — The deadline timer has one order

> **Type:** refactor
> **Scope:** client
> **Depends on:** 538
> **Declared paths:**
> - `docs/execution/540-deadline-timer-one-order.md`
> - `ui/Nx.UI.ViewModels/Workspace/DeadlineTimer.cs`
> - `ui/Nx.UI.ViewModels/Workspace/AnnouncementsViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomMuteCoordinator.cs`
> - `ui/Nx.UI.ViewModels/Workspace/State/RoomList.cs`, `ui/Nx.UI.ViewModels/Abstractions/IRoomMuteStore.cs`
> - `tests/app/Nx.UI.Tests/**`

## Findings

1. 538 gave `DeadlineTimer` an option `armFirst` that only the announcements use, and a paragraph that says why the others must not. The review of 538 showed that they may: mute and timeline rearm from inside `due()`, and where nothing does, the cost is one extra tick after a second that then arms the right end. All UI tests passed with the option always on.
2. `IRoomMuteStore.NextMuteExpiry(DateTimeOffset nowUtc)` takes a time that its implementation discards (`_ = nowUtc;`).

## Tasks

1. A tick always arms first and shows second. Remove `armFirst` and the text about it; keep one sentence on why the order matters.
2. Remove the unused parameter of `NextMuteExpiry`.
3. Confirm finding 1 in the code for each user of the timer (announcements, mute, timeline). If one of them can tick every second without end, or miss an end, stop and say so instead.

## Definition of done

- The tests of 538 are unchanged and pass. A test for mute and one for the timeline: after a tick with two ends the second one is handled at its time, and the timer does not keep ticking once per second. Use an existing test if there is one, and name it in the PR.

## Constraints

- Skills: `avalonia-client`, `csharp-conventions`, `testing`.

## Verification

Build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

- The waits and the maximum delay.
