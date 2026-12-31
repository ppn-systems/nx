# 771 — The open room and the chat list are not built again for nothing

> **Type:** perf
> **Scope:** `ui`
> **Depends on:** 763, 765 and 767 (merged). In parallel, keep out of their files: 810 (`ui/Nx.UI.Storage/LocalStore`, `StoredMessage`, `app/Nx.Shell/Services`), 809 (`ChannelFriendInviteSessionService`), 798 (server), 807 (test fixtures, among them `PictureScene` and `SectionScene`), 768 (`Workspace/Contacts/`, `SectionSwitcher.cs`, and its own lines of `WorkspaceViewModel.cs`), 766 (settings, shell). Whoever merges second merges master first
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/`, `Workspace/State/`, `Workspace/RoomStateCache.cs`, `Workspace/Rooms/RoomOpener.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Loading/WorkspaceLoader.cs`, `Workspace/Conversations/`, `Workspace/Refresh/WorkspaceRefresher.cs`, `Workspace/WorkspaceViewModel.cs`
> - `tests/app/`

## Context

Part of the smoothness plan. Since 767 a scroll builds few rows; what is left is work that changes nothing on screen. All of it runs on the UI thread, most of it right after a room opens or the connection returns.

## Findings

Read at `649e92f9`, not measured there. Line numbers may drift.

- **Pictures build the timeline one by one.** `OnMessageMediaBytesReady` (`MessageTimelineViewModel.cs:596`) and a sender's picture (:744) both end in `ScheduleRebuild` (:643), which joins only what arrives in the same pass of the dispatcher. Downloads end at different moments, so 20 pictures give up to 20 builds, each over all held messages (up to 200 stored, more after paging).
- The server cannot be asked for several: `RequestObjectDownload` carries one `ObjectId`. A list needs a new packet and a new wire version, and each file would still come alone. Four downloads run at once already (`MessageMediaHydrator`). So the **arrivals** are collected, not the requests.
- **A reload replaces rows that did not change.** `RoomTimelines.ApplyReloadedMessages` (:351) takes the loaded rows; `TryTakeNewer` (:692) keeps the held one only if it is newer. Two costs:
  - The loaded row has no `ImageBytes`. Every picture held in the open room is lost, its row is built without it, the file is read from disk again, and the row is built once more. This happens at an opening whose stored rows were shown first, and at every reconnect. `ApplyChanges` (:449) and a pushed change (`Put`, :773) replace the held row in the same way.
  - `RebuildIfBehind` (:719) compares with record equality, which compares `Reactions` and `MentionedMemberIds` by reference. Rows read twice from the store have new lists, also empty ones (the store writes `[]` and reads a new list), so an opening that brought nothing new builds twice. `MessageRowModel.IsSameMessage` has the right comparison, but it is private.
- **The list refreshes five times at a reconnect** (`WorkspaceLoader`): after the rooms (:193), in each of the two `ApplyLabels` (:271, :272), when the contacts answer (`OnContactsSnapshotApplied`), and at the end (:276). The server part of a start with stored rooms takes the same way, and its stored part draws the same list twice (:143, :145). Each refresh filters and sorts all rooms and runs `OnConversationListRefreshed`. An older master measured six, 4 to 17 ms for the first pass at 300 rooms on a desktop.
- `RetryFailedMedia` (:869) builds the open room at every reconnect, and the reload builds it again. The first build is needed only if a poll or a friend request card is shown (`IsOnline` decides what they offer, and nothing else in the rows). For a failed picture only the `Hydrate` at the end of the build matters: its mark stays until the bytes come (`TimelineEntryProjector.cs:432`).

## Tasks

1. Pictures of messages and of senders: the first shows at once; those that follow within 100 ms show together at the end of that time, and so on while more arrive. Use the workspace's `TimeProvider`.
2. A row that replaces a held one and has the same stored object takes over what this device added: the picture's bytes and the size read from them. This holds for a reload, for `changes` and for a push. If the row then says the same by content, lists included, a reload keeps the held one. One comparison for this, for `RebuildIfBehind` and for `IsSameRow`, not three.
3. Reconnect, and the server part of a start with stored rooms: the list refreshes once for the rooms, once for both label sets, and once when the contacts have answered. With nothing stored it is at most three as well. The stored part of a start draws the list once before it opens a room.
4. `RetryFailedMedia` asks again for what failed at once, also when the reload never answers, and builds rows only for a poll or a friend request card.

## Constraints

- Task 1 must delay nothing else. `ScheduleRebuild` takes a set `_staleRoomId` as "a pass is posted": if a waiting picture sets it, the next pushed message waits too. A push, a poll, a recall or an act of the member (also a tap on a picture: `LoadPreviewAsync` ends in the same method) shows in its own pass and takes the waiting pictures along, and nothing is built for them afterwards.
- No waiting that starts again with each picture: a slow row of downloads would show nothing until its end.
- Whoever reads the rows before the pass (`ShowStaleRows` in jumps and the intake) finds them up to date. A trim (`Drop`) builds the rows itself after it let pictures go, so it builds nothing before that for waiting pictures alone. Nothing is built after the room was left or the workspace closed.
- Task 2 never brings back what is gone: a recalled message, one that ended, or one whose file was removed (796) keeps no bytes. `PictureBudget` still lets pictures go, and what it let go is not read again by a reload.
- Task 3: labels do not wait for slow contacts, and show also when the contacts read fails (today they are applied before it is awaited). `ApplyLabels` still rebuilds the quick labels of the open room, and every other caller still gets its refresh from it: a label push, a label edit, and `LoadCustomerConversationsAsync` (:320), which has no other. The one refresh for the labels comes after the notices and quick replies are applied. After a failed contacts read the first list is still drawn.
- No wire, store or schema change, no new package. If a test must move its fake clock on to see a later picture, do that; do not weaken what it expects.

## Definition of done

Each is a test and counts instead of measuring time. Those marked (guard) pass today; show in the PR that the wrong fix named above breaks them. All others fail without their task.

- [ ] 20 message pictures that arrive in 20 passes within 100 ms build the rows at most twice, and all 20 show; the same for 10 sender pictures. The first shows in its own pass.
- [ ] (guard) A message pushed while pictures wait, and a picture the member tapped, show in their own pass; when the 100 ms are over nothing more is built. The same wait builds nothing after a change of room and after closing.
- [ ] Opening a stored room to which the server adds nothing builds its rows once. Give the second read **new** objects with `new List<...>()` (or use the real store): `SectionScene` returns the same instances, and an empty `[]` is one shared object, so both prove nothing.
- [ ] A picture shown from disk is read from disk once over that opening and a reconnect, and its row never loses it meanwhile. With a new reaction from the reload, or an edit that is pushed, it keeps the picture and shows the change. With its file removed, or recalled, no bytes are left.
- [ ] (guard) A changed text, reaction, mention or sender name in the second read still shows.
- [ ] A reconnect with 300 rooms and nothing unread refreshes the list at most three times, and in an internal room with no poll and no friend request card builds the rows once, also with a failed picture. A start with stored rooms refreshes once before its room opens.
- [ ] (guard) While the reload is held, a failed picture is asked for again and a poll can be answered again.
- [ ] (guard) At a reconnect labels show while the contacts read is held, and when it fails. A label push refreshes the list, and so does the return of the right to customer conversations.
- [ ] `OneRebuildPerBurstTests`, `PushedBurstTests`, `PictureMemoryTests`, `PicturePreviewLoadTests`, `WorkspaceRefreshOrderTests` (list drawn after a failed contacts read) and `WorkspaceReconnectTests` keep their expectations.
- [ ] All parts of `Nx.UI.Tests`, one after another, and `tests/architecture/Nx.Architecture.Tests` pass; the PR gives the counts before and after; a draft pull request with a green `CI gate`.

## Out of scope

- The second read of the stored messages after an empty sync (`RoomSyncSessionService.LoadMessagesAsync`). It runs off the UI thread, after the rows are on screen, and in files of 810; what it cost the screen is task 2.
- The chat list behind an open conversation on a phone, the refresh on opening contacts, the search for a room in `ApplySyncedRooms`, and any delay of the search box.
