# 497 — A disappearing message leaves the open conversation when its time is up

> **Type:** fix
> **Scope:** client chat
> **Depends on:** 492 (on `master`; it changes the same files)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/**`, `ui/Nx.UI.Core/**`, `ui/Nx.UI.Storage/LocalStore/**`
> - `app/Nx.Shell/Services/Rooms/**`, `app/Nx.Shell/Services/Session/WorkspaceModelMapper.cs`
> - `tests/app/**`, `.agents/skills/avalonia-client/SKILL.md`

Read the `avalonia-client`, `chat-rules` and `testing` skills first.

## Findings

Read in the code of `origin/master`, not reproduced. Confirm with a failing test first.

1. A room can make its messages disappear after a time. The server and the local store both leave ended messages out of every read, and the room list drops an ended preview with a timer (`RoomList.ExpireMutes` / `NextMuteExpiry`). The photo viewer has its own timer (`RoomPhotoViewerAdapter.WatchExpiry`).
2. The timeline has none. `RoomTimelines` holds the rows of loaded rooms in memory and looks at `ExpiresAtUtc` only while it merges a load, and for messages kept on this device only at a load. No push says that a message ended. So a conversation that stays open, or is opened again from memory, keeps showing the text and files after their time, as long as the app runs. The member and the sender believe they are gone.

3. 492 added what a removal needs: `MessageTimelineViewModel.DropHidden` and `RoomTimelines.BlankQuotes`. Reuse them where the behaviour is the same.

## Tasks

1. A row whose time is up leaves the timeline of every loaded room, open or not, without a reload, at most a few seconds late. Its quotes in other rows, the pinned bar, the details panes with photos and files, the in-room search results that are shown, an open reply to it, and a kept message on this device are treated as after a recall or a removal today; list in the PR what each of them does.
2. One timer serves it, set for the next end and re-armed when rows change, as the room list does; share that scheduling instead of writing a third copy. No timer runs when no loaded row can end. A long sleep of the computer or a changed clock leads to a check at wake-up or at the next activity, not to a wrong state.
3. The scroll position stays when a row above or below the visible part leaves, and a text selection or a running composition in the composer is not disturbed.
4. A file or picture of an ended message can no longer be opened or saved from this app's screens. Files the member already saved are theirs.
5. A row that ends while a load or a push of it runs does not come back.

## Constraints

- No server, contract or socket change; time comes from `TimeProvider`.
- 10,000 loaded rows: the check on a change of one row must not scan all rooms. Say how it is done.

## Definition of done

- [ ] Tests with a fake clock: open room, loaded but not open room, kept message, several rows with different ends, a row without an end stays, timer armed only when needed, a clock that jumps
- [ ] Tests for the quote, the pinned bar, the reply draft and the scroll position
- [ ] The PR lists which new tests fail on `master`
- [ ] Every command below exits `0`

## Verification

Build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`, and build `app/Nx.Desktop`, as `AGENTS.md` describes.

## Out of scope

- Erasing the local database pages of ended rows earlier than the purge does; a countdown on the message.
