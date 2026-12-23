# 531 — The room edit dialog saves to the room it was opened for, and only what was changed

> **Type:** fix
> **Scope:** ui
> **Depends on:** none (master holds #694)
> **Declared paths:**
> - `docs/execution/531-room-edit-dialog.md`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/**`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (the call that opens the dialog, only if its signature changes)
> - `tests/app/**`

## Findings

1. `EditRoomProfileModalViewModel.Open` fills the form from one room, but `SaveAsync` and `PickAvatarAsync` take `_room.ActiveRoom` / `_room.ActiveRoomId` at the moment of the click. Nothing closes the dialog when another room becomes active (opening a notification does that). A save then writes room A's name, topic and picture id to room B.
2. `SaveAsync` sends the name, the topic and the picture id as they were at `Open`. Live room updates reach the room cache, not the open form. A save that changes only the topic undoes a rename or a new picture that another administrator made meanwhile; after the sweep of #694 has deleted the old picture it is refused with `Invalid`, again and again.
3. `_applySaved` then writes the same old values into the room cache.
4. The room cache is current while connected: every change of a room's profile is announced to its members and the room is read again.
5. `RoomActionsViewModel` (line 132) and `RoomManagementViewModel` (line 172) send all of a room's settings through `UpdateRoomManagementAsync`.

## Tasks

1. The dialog belongs to the room it was opened for. Save and picture upload go to that room, whatever is active now. If that room has left the list (removed from it, room closed for this member), the save sends nothing and the usual failure is shown.
2. Decide what happens to an open dialog when another room becomes active, and say it in the PR. Preferred: it stays open with the typed text and saves to its own room.
3. On save, a field the user did not change since `Open` takes the value the cache holds now; a changed one is sent as typed. The picture counts as changed only when one was picked in this dialog.
4. What is put into the cache after a successful save is built from the same values that were sent, on the room as the cache holds it then.
5. Check the two callers of finding 5 for the same two faults (wrong room, old settings sent back). Fix what is real and small inside the declared paths; otherwise report it.

## Definition of done

- Tests, each failing without the fix: the active room changes while the dialog is open, then save, and then pick a picture: both calls name the first room, and the second room's cache row is unchanged; renamed elsewhere, topic typed here: both stay; picture changed elsewhere, name typed here: the new picture id is sent; the same field on both sides: the typed one is sent; the opened room gone from the list: nothing sent, failure shown.
- For a room managed by an organization unit, an untouched name follows a rename of the unit, so the server does not refuse the save.
- Tests or a stated finding for task 5.
- Existing tests pass without being weakened; an assertion that pins the old behaviour of finding 1 may be corrected, and the PR names it.

## Constraints

- Skills: `avalonia-client`, `chat-rules`, `csharp-conventions`, `testing`.
- No change to a packet, to `server/`, `app/` or to any text. No extra request before the save.
- Prompt 530 (own profile dialog, `Workspace/Profile/**`) runs in parallel: do not touch its files.

## Verification

Build and test `Nx.UI.Tests` and `Nx.Architecture.Tests`; build `app/Nx.Desktop`.

## Out of scope

- The room administration page of the portal.
- Two people editing the same text field at once.
