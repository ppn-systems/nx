# 453 — A room list reload keeps what arrived while it ran

> **Type:** fix
> **Scope:** app
> **Depends on:** nothing (PR #594 is on `master`). PR #590 is open and edits the composer and a few lines of `WorkspaceViewModel`; keep your edits there small.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/State/**`, `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/**`, `ui/Nx.UI.ViewModels/Workspace/Conversations/**`, only callers of a changed cache method
> - `app/Nx.Shell/Services/Rooms/**`, `app/Nx.Shell/Services/Omnichannel/OmnichannelRoomSessionService.cs`, `ui/Nx.UI.Storage/LocalStore/**`, `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs`
> - `tests/app/Nx.UI.Tests/**`

## Findings

Read in the code, not reproduced; start with failing tests.

`WorkspaceViewModel` takes `_cache.Revision`, loads the room list, and hands the result to `RoomList.Reconcile`. `LoadNetworkWorkspaceAsync` awaits several more requests between the two; it runs at every start and reconnect, which is when missed pushes arrive.

- `Reconcile` puts back what counts in `Revision`: pushed syncs, removals and added rooms. Nothing else raises `Revision`.
- `ApplyMessage` changes `LastSeq`, `LastReadSeq`, `UnreadCount`, `MentionCount`, the preview and the activity time of a room. `UpdateRoomReadState` changes the read state, `UpdateRoom` and `ApplyPreferences` change pin, mute, title and customer data. A list that was asked for earlier overwrites all of it.
- Result: a message that arrives during the reload is in the timeline, while the room shows no badge, the old preview and the old place in the list until the next message or reload. The reverse also happens: a room read on another device, or here, during the reload shows as unread again.
- The local store has the same question. `RoomSyncSessionService.LoadRoomsAsync` replaces every stored room with the loaded list; a room removed or changed on disk meanwhile is written back, and the next start without a network shows it. Check whether that is so.

## Tasks

1. A reload never takes back a newer fact about a room, whatever changed it: a message, a read state, a preference, a saved edit or a customer push. Prefer comparing what the values carry (sequence numbers, read position) over remembering more history where that decides it.
2. What the server knows and the app does not still wins: messages missed while offline raise the badge, a preference changed on another device arrives, a room no longer in the list goes away.
3. The unread count is a number the server computed for one `LastSeq`. Say in the PR how it is combined with messages that arrived after it, so that none is counted twice and none is lost.
4. Settle the local store question: fix it if it is real, and say what you found if it is not.

## Constraints

- The badge is never derived from the rows that happen to be cached: most rooms have none.
- No extra request and no blocking of pushes while a reload runs.
- What is kept for this does not grow with the length of a session.

## Definition of done

- [ ] Tests with a room list load held open while something arrives, each failing on `master`: a new message, a mention, a message in the open room read at once, a read on another device, a mute or pin, a customer push. The badge, preview and order are right after the load ends.
- [ ] Tests that the server still wins: messages missed while offline, a preference changed elsewhere, a room that is gone.
- [ ] A message already contained in the loaded list and pushed as well is counted once.
- [ ] A test or a stated finding for the local store.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The message timelines, the server, splitting `WorkspaceViewModel`.
