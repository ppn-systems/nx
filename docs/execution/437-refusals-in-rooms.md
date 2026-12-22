# 437 — A refused room, member or profile action is told to the member

> **Type:** fix
> **Scope:** ui, app
> **Depends on:** PRs #571, #572 and #576 merged (this prompt starts after them and uses their patterns)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/**`
> - `ui/Nx.UI.Core/Abstractions/**`, `ui/Nx.UI.Core/Localization/**`, `ui/Nx.UI.Core/Resources/**`
> - `ui/Nx.UI.Components/**` where a message or a disabled state is shown
> - `ui/Nx.UI.Showcase/**`
> - `app/Nx.Shell/Services/**`
> - `tests/app/Nx.UI.Tests/**`

## Findings

From the Follow-ups of PR #571 and issue #577, read from the code. Confirm each before changing it; line numbers have moved.

- `IWorkspaceSession.MarkReadAsync` returns no status. For an internal room `SocketWorkspaceSession` discards what the server said, and the timeline and "mark all read" then show the room as read although the server refused. The omnichannel path updates only on `Ok`.
- These view models leave an exception unhandled or a refusal silent: `RoomActionsViewModel` (clear history, leave, delete), `RoomMembersViewModel` (role, remove), `AddRoomMembersModalViewModel`, `RoomBoardViewModel`, `QuickBoardModalViewModel`, `RoomQuickLabelsViewModel`, `RoomPeerRelationshipViewModel` (friend request, cancel, respond), `ProfileModalViewModel` (own profile and picture), `ConversationLabelManagerViewModel`, `NewDirectChatModalViewModel` (its dialog closes before a refused open), `ConversationListViewModel` (manual unread), and leaving a room from `WorkspaceViewModel`.

## Tasks

1. `MarkReadAsync` gives its `OpStatus`. The local read state changes only on `Ok`; otherwise the room stays unread and a later focus or sync tries again, without a loop and without a message.
2. Every action in the list ends in one of three visible results: done; refused, with the reason the existing texts can give; no answer, which says that it is not known whether it took effect. Reuse what PR #571 built; do not write the same try/catch in twelve classes.
3. A dialog stays open with its input until the action is done. A busy flag is cleared on every path. Closing the dialog or switching the room meanwhile never shows the result in the wrong place.
4. Leave, delete, clear history and remove member change the local state only after the server's `Ok`.
5. Search `ui/Nx.UI.ViewModels/Workspace/` for the same pattern and list in the PR what you found and left.

## Definition of done

- [ ] For each action: a test for refused and one for no answer; each fails on master. Shared theory tests are welcome.
- [ ] A refused mark-read leaves the unread count; a test with "mark all read" where one of three rooms is refused.
- [ ] New texts exist in both languages.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The server, the wire, `wasm/`, the omnichannel screens, splitting view models.
