# 449 — Split `RoomStateCache` by responsibility

> **Type:** refactor
> **Scope:** ui
> **Depends on:** nothing. PRs #590 and #593 are open and edit `WorkspaceViewModel.cs`, `MessageComposerViewModel.cs`, `MessageTimelineViewModel.cs`, `ConversationListViewModel.cs` and `CustomerInfoViewModel.cs`: change as few lines there as you can, and merge `origin/master` when they land.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs` and new files under `ui/Nx.UI.ViewModels/Workspace/**`
> - the callers of `RoomStateCache` under `ui/Nx.UI.ViewModels/Workspace/**`, only where a moved member is named
> - `tests/app/Nx.UI.Tests/**`

## Findings

`RoomStateCache.cs` has about 1040 lines and holds four kinds of state, each with its own rules:

- **The room list:** rooms, what pushes changed since a revision (`Reconcile`, `ApplySyncedRooms`, `UpsertRoom`, `RemoveRoom`), preferences, mutes and their expiry, read state.
- **The timelines:** loaded and pending rows of each room, reload, older pages, insertion by `RoomSeq`, reactions, local removal.
- **Messages only this device holds:** `Settle`, `Restore`, `TryBeginSendAgain`, `DropKept`, expiry, the limits on what goes to disk, `Held` and `Released`.
- **Small sets:** starred messages, loaded attachments, saved attachment paths, active members, quick replies.

Timelines and kept messages touch each other: a dropped timeline gets its kept rows back, a page that brings the server's copy ends the kept one, an expired one leaves the rows. That link is the hard part.

## Tasks

1. Give each kind of state one type with its own file, holding its fields and rules. No partial classes, no interface with one implementation, no type that only forwards.
2. Make the link between timelines and kept messages explicit and one-way: name in the PR which type knows the other, and why.
3. Decide what remains of `RoomStateCache`: the owner of the parts, with the operations that cross them. A caller that needs one part gets that part where this does not enlarge the conflict with the open PRs; otherwise leave the caller and list it in the PR.
4. Delete members nothing calls. A member read by tests only goes too, with its test rewritten to look at behaviour.

Nothing a member sees changes: order of rows, unread counts, order and number of events, what is written to disk. A fault you find is reported in the PR and not fixed here. Known already: a room list load that is running can bring back a room that was removed meanwhile.

## Definition of done

- [ ] No file that comes out of the split holds two of the four kinds of state, except the owner, which holds none itself.
- [ ] Existing tests pass with changes to names only; every other changed test is explained in the PR.
- [ ] Tests on the new types for the link in task 2: a timeline dropped with kept rows, a reload that brings the server's copy, an expired kept message. Each fails when its rule is removed.
- [ ] No extra copy of a room's rows and no extra pass over them where the old code had none.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Splitting `WorkspaceViewModel`, the local database, views, the server.
