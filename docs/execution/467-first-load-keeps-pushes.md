# 467 — The first load of a room keeps what was pushed meanwhile

> **Type:** fix
> **Scope:** ui
> **Depends on:** PR #615 (on `master`)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (only `SelectRoomCoreAsync`)
> - `ui/Nx.UI.ViewModels/Workspace/State/RoomTimelines.cs`, `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageTimelineViewModel.cs`
> - `tests/app/**`

## Findings

Read in the code, not run. Reproduce the first case with a failing test before you change anything; if it does not fail, stop and report that.

- `SelectRoomCoreAsync` shows the rows on disk (`SetRoomMessages`, which counts the room as loaded), then awaits `LoadMessagesAsync`, then replaces the rows with a second `SetRoomMessages`. A row pushed between the two is only in `_roomMessages`, so the replace drops it. `_pendingRows` covers only what was pushed before the first of the two.
- It is lost when the push came after the server had answered, and whenever the load failed: `LoadMessagesAsync` then returns the local store, which pushes do not write for internal rooms. Overseen rooms return an empty list on a failure.
- The same replace puts an older copy of a row over one that a push changed meanwhile (edit, recall, reaction).
- `PhotoViewerPageLoaded` then compares the open viewer with the replaced rows, so a dropped picture leaves the viewer too.
- `RefreshOpenRoomAsync` does not have this fault: it takes `CopyMessages` before the load and calls `ApplyReloadedMessages`, which keeps rows that arrived meanwhile and the copy with the higher `ModSeq`.

## Tasks

1. Give the first load the same rule as the reload, through `ApplyReloadedMessages` or one shared core, not a third merge.
2. Rows pushed before the disk read keep surviving, as now, also when the server's page does not contain them. Afterwards nothing of the carry-over is left for the room: a later clear of the history must not bring rows back.
3. After a failed load no row that was on screen disappears.
4. If `_pendingRows` has no use left, delete it.

## Constraints

- A message recalled, deleted for me or expired during the load does not come back, and a history cleared during it stays cleared. Say in the PR how each is kept out.
- Kept messages (not sent yet) stay exactly once.
- Opening a room still scrolls to the end, marks it read and counts nothing as "new below".
- A room left or removed during the load gets no rows.
- No extra request to the server and no extra read of the local store.

## Definition of done

- [ ] Tests, each red without the change: push during the network load after the disk rows were shown; the same with a failed load; an edit pushed during the load; a picture pushed during the load stays in the open viewer.
- [ ] Tests that stay green: push before the disk read; recall, delete for me and clear during the load; the room switched during the load.
- [ ] The PR says what happens without disk rows (first visit), with a test.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- Writing pushes of internal rooms to the local store.
- Splitting `WorkspaceViewModel` (its own prompt, right after this one).
