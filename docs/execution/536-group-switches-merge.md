# 536 — Group switches keep what somebody else changed

> **Type:** fix
> **Scope:** ui
> **Depends on:** 531
> **Declared paths:**
> - `docs/execution/536-group-switches-merge.md`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomManagementViewModel.cs`
> - `tests/app/Nx.UI.Tests/Rooms/RoomManagementViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/Workspace/**`

## Findings

1. `UpdateRoomManagement` sends all switches of a group. `RoomManagementViewModel` keeps the wanted state per room in `_pending` as a whole `Switches` value, taken from the screen when a switch is pressed.
2. While a save is in flight, another manager's change can arrive and update the held room. `Load` then keeps showing `_pending`, and the next turn of the loop in `SaveAsync` sends `_pending` again. The other manager's switch is set back on the server without anybody having touched it here.
3. When the loop ends, `Show(saved)` draws the values of the last save, not those of the held room. The other manager's change disappears from the screen until the next load of the room, and pressing any switch then sends the old value.
4. A refused save has the same end: `saved` can be the state from before the other manager's change.

## Tasks

1. Keep per room only the switches the user changed, each with its wanted value. What is sent is the held room (`HeldOr`) with those changes applied, computed again for every call.
2. While a save runs the screen shows the held room with the changes that are not saved yet.
3. When the loop ends, the screen shows the held room. After a success that includes what was saved; after a refusal the changes are dropped and `SaveFailed` is set as today.
4. A switch pressed again while its save is in flight keeps today's rule: the newest wish wins and an earlier answer never undoes it. Pressing it back to the saved value leaves the saved value.
5. If another manager changes the same switch while this user's wish is unsaved, this user's wish is sent: it is the later one.

## Definition of done

- Tests: another manager's change of switch B arrives while the save of A is in flight, then the user presses C. The second call carries B's new value, the applied room and the screen show it. The same change with a refused save: the screen shows B's new value and A as before. A pressed twice during one save. The same switch changed by both. The room left the screen meanwhile.
- Each new test fails on `origin/master`, or the PR names the ones that only pin today's behaviour.
- All existing tests of the class pass without a loosened assertion.

## Constraints

- Skills: `avalonia-client`, `csharp-conventions`, `testing`. View-model tests with background work use `[SingleThreadFact]`.
- The class gets simpler or stays its size: replace the present bookkeeping, do not add a second one beside it.

## Verification

Build `ui/Nx.UI.ViewModels` and `app/Nx.Desktop`; build and test `Nx.UI.Tests` and `Nx.Architecture.Tests`.

## Out of scope

- The packet and the server. Two managers who save in the same moment, before either change was pushed, still overwrite each other; that is accepted.
- The dialog for disappearing messages, which reads the held room when it saves.
