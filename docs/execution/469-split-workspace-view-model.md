# 469 — WorkspaceViewModel is split by responsibility

> **Type:** refactor
> **Scope:** ui
> **Depends on:** PR #617 and PR #618 (on `master`)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/**`
> - `ui/Nx.UI.ViewModels/Shell/**`, `ui/Nx.UI.Components/**`, `ui/Nx.UI.Showcase/**`, `app/Nx.Shell/**` only where a moved public member is used
> - `tests/app/**` only where a moved member is used

## Findings

`ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` does at least six jobs. Read on `master` at 8580f96f (1713 lines):

| Job | Members now |
|:--|:--|
| Building the child view models and wiring their events | constructor |
| First load, cached render, network load, reload of the room list, resync | `InitializeAsync`, `RenderCachedWorkspaceAsync`, `LoadNetworkWorkspaceAsync`, `ReloadRoomListAsync`, `WithOverseenRoom`, `OpenFirstRoomAsync`, `SyncWorkspaceAsync` |
| Opening, reloading and closing the open room | `SelectRoomCoreAsync`, `RefreshOpenRoomAsync`, `ShowCaughtUpMessagesAsync`, `RefreshRoomDetailsAsync`, `CloseGoneRoom`, `DropRemovedRoom`, `CloseActiveRoom` |
| Connection state and the resync after a reconnect | `IsReconnecting`, `AttachConnection` to `ResyncAfterReconnectAsync` |
| Turning session events into cache and view changes | the `OnSession…` handlers, member names included |
| Contacts, strangers, groups and direct chats | `OpenStrangersFilterAsync` to `StartDirectChatAsync` |

## Tasks

1. Give each job that has its own state or its own lifetime a class of its own, in the sub-folder it belongs to. Real classes with their own dependencies: no `partial` files of the same class, no class that takes the whole `WorkspaceViewModel`, no base class.
2. State moves with its job (`_resyncRunning`, `_connectionDroppedDuringResync`, `_firstLoadDone`, `_openedFromCacheOnly`, `_listLoads`) and has one owner.
3. `WorkspaceViewModel` keeps what the views bind to, the composition and the public entry points. Move a bound property only if the view reads better for it; then change the view, with no forwarding property left behind.
4. Each subscription to the session is released by the class that made it. A handler that runs after dispose does nothing, as now.
5. A class that ends up over 400 lines, or that needs more than about eight collaborators, is a sign of a wrong cut: change the cut or say in the PR why it stays.
6. Delete what turns out to be unused.

## Constraints

- No behaviour change. The order of cache writes, notifications and awaits stays: the comments in the code name the races they close. A fault you find goes into the PR as a follow-up, not into the diff.
- Subscription order stays where a comment depends on it (`RoomPreferencesChanged` after the mute coordinator).
- No test is deleted or loosened. Tests that build a `WorkspaceViewModel` keep passing without a new constructor argument.
- Commit per job moved, each building on its own.

## Definition of done

- [ ] `WorkspaceViewModel.cs` is under 700 lines, and the PR has a table: class, job, lines, state it owns.
- [ ] No new class refers to `WorkspaceViewModel`.
- [ ] The number of passing UI tests is the same as on the base commit, plus new ones; both counts are in the PR.
- [ ] A test for each new class that owns state which the existing tests reach only through the whole workspace (say which already do).

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- `MessageTimelineViewModel`, `MessageComposerViewModel`, `ActiveRoomViewModel` and other large classes.
- Moving test files.
