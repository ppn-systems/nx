# 654 — The app builds only what is shown

- **Type:** perf (client)
- **Scope:** hidden dialogs and sections, reading local rooms, the refresh after a start
- **Depends on:** nothing. Prompts 652 (picture memory) and 653 (rebuilds) run at the same time; leave the photo viewer's inside and the timeline to them.
- **Declared paths:** `ui/Nx.UI.Components/`, `ui/Nx.UI.ViewModels/Workspace/Loading/`, `ui/Nx.UI.ViewModels/Workspace/Rooms/`, `ui/Nx.UI.Storage/LocalStore/`, `app/Nx.Shell/`, `tests/app/`

## Findings

- `AppShellView`, `WorkspaceView` and `SettingsModalView` build about fifteen dialogs, contacts, details and ten settings sections at the start and only hide them. `Controls/LazyPart` exists for exactly this.
- Nine code-behinds under `Views/` carry the same handler that closes a dialog on a tap beside it, while `DialogBehavior.Close` is already bound on the same element. `RoomNotifyLevelViewModel`, `MuteConversationModalViewModel` and `RoomDisappearingViewModel` repeat the same dialog state (which opening an answer belongs to, saving, failure, close).
- `SqliteLocalWorkspaceStore.LoadRoomsAsync` reads and decodes all rooms twice on the way to the first screen.
- `WorkspaceLoader` waits for quick replies, labels, customer labels, notices and contacts one after another before it refreshes the open room.

## Decided

1. A dialog or settings section is built when it is first shown, and kept from then on.
2. Closing on a tap beside a dialog is a property of `DialogBehavior`, set exactly on the dialogs that have it today. The three view models share a base for what they repeat.
3. Rooms are read once.
4. The open room is refreshed first. Reads that do not depend on each other run together, applied in today's order.

## Definition of done

- Numbers before and after in the PR: controls built until the first screen, desktop and phone layout; room rows decoded per load.
- A test that counts what is built at the start and fails when a dialog is built while closed; it finds a dialog added later.
- Tests: every dialog opens, takes the focus, closes by its button, Escape, the phone's back button and a tap beside it exactly where it did, the first and the second time.
- A slow or failed read of labels no longer holds up the open room.

## Constraints

- Remove code rather than add layers. No compatibility path for an earlier build. A test that only pinned what you replace goes; name it in the PR.
- The findings come from reading code, not from measuring. Check each one first; where it proves wrong or worth nothing, leave the code and say so in the PR.
- D17: a dialog built late obeys the lock like the others.
- No visible jump when something is built on first show.
- The server limits how many requests a connection may send at once; stay below it.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests` in full.

## Out of scope

Pictures (652), rebuilds (653), how the dialogs look.
