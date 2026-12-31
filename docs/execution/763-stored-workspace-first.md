# 763 — A signed-in member sees the stored chats at once, and no sign-in form in between

> **Type:** feat
> **Scope:** `ui`
> **Depends on:** 762 (merged). In parallel: 767 (reused rows; owns `ConversationListView.axaml` and `Views/Timeline/`), 769 (CRM loading; owns `Workspace/Customers/`), 786 (deletes client tests). 768 and 771 follow after this one
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Shell/`, `ui/Nx.UI.ViewModels/Workspace/Loading/`, `Workspace/Contacts/`, `Workspace/State/RoomList.cs`, `Workspace/WorkspaceViewModel*.cs`, and the file of `RoomPeerRelationshipViewModel`
> - `ui/Nx.UI.Components/Views/AppShellView.axaml` and `.axaml.cs`, one new view for the start screen beside it
> - `ui/Nx.UI.Core/` (contacts snapshot, one member at most), `ui/Nx.UI.Storage/`, `app/Nx.Shell/Services/Contacts/`, `app/Nx.Shell/Services/Rooms/RoomSyncSessionService.cs`, the Showcase fake of the contacts
> - `app/Nx.Android/MainActivity.cs` (theme attribute only), `app/Nx.Android/Resources/values*/`
> - `tests/app/`

## Context

The owner finds the app not smooth on phones (2026-12-31). A signed-in member who starts the app sees the sign-in form for a moment, and then waits until every server list has answered, although the stored rooms are read within 2 to 3 ms after the data opens. Measured headless with a delayed server: 173 to 179 ms at 80 ms for each request, 405 ms at 200 ms.

## Findings (master 2d24ec66)

- `AppShellViewModel.AttachAsync` (`AppShellViewModel.cs:432`) awaits `workspace.InitializeAsync()` before it sets `ActiveWorkspace` (:465). `WorkspaceLoader.InitializeAsync` (:84) draws the store first and then awaits `LoadNetworkAsync`.
- The data of an account opens only with the key share of the server (D17); while it is closed `AttachAsync` goes to `HoldClosedAsync`. That stays. What this prompt saves is the lists after it.
- `OpenClosedAsync` in `AppShellViewModel.LocalData.cs` (:165-166) awaits `AttachAsync`, then `GoBackAsync` (:221), which opens the room the member left. With an earlier workspace a room the member opened meanwhile would be replaced.
- **Fault today:** `ContactSessionService.LoadContactsAsync` (:29) answers `ContactsSnapshot.Empty` when the server refuses. The contacts then empty, the badge falls to 0, and `ContactConversations.SyncStrangerFlags` marks every direct chat as a stranger's and takes it out of the main list.
- `RoomPeerRelationshipViewModel.Refresh` shows the stranger banner and "send friend request" while the friends list is still empty. Today nobody sees it, because the workspace is not visible before the contacts answer.
- `IsStranger` is already in the stored JSON of a room, but `RoomSyncSessionService.LoadRoomsAsync` stores the server's rooms without it before the contacts are read. `RoomList.cs:137` keeps it only in memory.
- `IsShowingChooseServer` starts as true, so the form is drawn while the accounts are being listed. `_isRestoringAccounts` is true until **all** accounts are restored, `_isStartUpRestoreRunning` until the first one is.

## Tasks

1. Split the first load: the stored part, then the server part. When the stored part showed rooms, the shell shows the workspace right then and the server part goes on behind it. With **nothing stored** today's order stays, also for a failed load (scope removed, error reported).
2. Decide and test each of these for the time between the two parts: `scope.IsLoading` for a tapped notification (`AppShellViewModel.PushTarget.cs`); the lock and the idle time, which are decided before anything is shown; an account that lost the screen meanwhile (`allowedAt`); an attach that overtakes another; a sign-out or an ended session during the load; a session disposed while the server part runs. An exception of the server part never becomes unobserved.
3. `GoBackAsync` runs right after the stored part, and only if the member has not chosen a room, a section or another account since.
4. A contacts read that was refused or failed keeps friends, requests, badge and stranger flags as they were. The caller can tell "answered" from "not answered"; an empty answer that is Ok still empties the list.
5. Until the first Ok read of a session the relationship of a direct chat is **not known**: no stranger banner and no offer of a friend request, unless the stored flag says stranger. It is refreshed when the contacts arrive.
6. The stored flag survives: replacing or storing rooms from the server keeps the flag the store has for that room; only the pass after an Ok read changes it. No new column and no new personal data.
7. A start screen (app background and the logo that is already in the app, no text beyond an accessible name) stands instead of the form while the accounts are listed and until the **first** account is settled: workspace, closed account, privacy gate, required password or sign-in needed. No stored account gives the form as soon as the list is read. Any act of the member ends it. Do not change the meaning of `IsShowingChooseServer`: the gate, the closed data and the Back key depend on it; add a property of its own for what the view shows.
8. `ChooseServerView` is built only when it is shown first (`KeptPart`, as the parts below it in `AppShellView.axaml`). Focus and the remembered account behave as before.
9. Android: one plain launch background in `values` and `values-night`, in the background colours of the app's themes. Do not promise "no flash" in the PR: the member's own theme can differ from the system's.

Nothing of a closed account (name, room, count) is in the tree at any time (D17). Lock, key check (D2) and privacy gate are unchanged.

## Definition of done

- Tests: stored rooms are shown while every server list is held back, with the data already open; with nothing stored nothing changes; each case of task 2; a room opened by the member during the load stays open; a refused contacts read leaves 6 friends, the badge and the main list as they were, also after a restart from the store; a friend's chat shows no banner while the contacts read is held; a stranger stays out of the main list after a restart in which the contacts never answered; the form is never effectively visible during a restore with a stored account, and no `ChooseServerView` exists after a signed-in start; two accounts of which the first needs a sign-in show the form without waiting for the second.
- No test asserts milliseconds.
- The existing attach race, overlapping attach, restore, push target, privacy gate and local data tests pass with their expectations unchanged. If one must change, the PR names it with the reason.
- UI tests (in parts, one after another) and `tests/architecture/Nx.Architecture.Tests` pass. Pictures of the start screen at 360 and 1320 wide in both themes, looked at by you.
- A draft pull request with green `CI gate`.
