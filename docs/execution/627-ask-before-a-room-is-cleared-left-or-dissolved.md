# Prompt 627: deleting a history, leaving and dissolving a group ask first

- Type: `fix`
- Scope: `ui`
- Depends on: none. 625 changes room titles and the message box in parallel, 622 the local store; merge `origin/master` when told.

**Declared paths**

```
ui/Nx.UI.ViewModels/Workspace/Rooms/
ui/Nx.UI.ViewModels/Workspace/Contacts/                 (leave from the group list)
ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel*.cs    (wiring only)
ui/Nx.UI.Components/Views/                              (the new dialog, DangerActionsView, ManageGroupPaneView, GroupsTabView and the hosts that show dialogs)
ui/Nx.UI.Core/Resources/Strings.resx, Strings.en.resx
ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs
tests/app/Nx.UI.Tests/
docs/execution/627-ask-before-a-room-is-cleared-left-or-dissolved.md

ui/Nx.UI.ViewModels/Workspace/Refresh/WorkspaceRefresher.cs   (issue 807: what a clear takes away)
ui/Nx.UI.ViewModels/Workspace/State/RoomTimelines.cs          (issue 807: the sequence a room is cleared up to)
ui/Nx.UI.ViewModels/Workspace/State/RoomLoad.cs               (issue 807: pages asked for before the clear)
ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs               (issue 807: the forwarder; DropKept goes)
```

The last four were approved on issue 807, for that purpose only.

## Findings

1. `RoomActionsViewModel.ClearHistoryAsync` runs on the first click of "Xóa lịch sử trò chuyện": nothing asks, and it cannot be taken back. `LeaveAsync` and `DeleteAsync` do the same, and so does `ContactConversations.LeaveGroupAsync` from the group list of the contacts.
2. "Giải tán nhóm" is only in the manage pane (`ManageGroupPaneView.axaml:21`); the details pane, where history and leaving are, does not have it, so the owner did not find it.
3. `DeleteAsync` is gated by `_canManage()`. The server's rule is `RoomAuthorizer.CanDeleteRoom`: the owner of the room or an organization administrator or owner, never a direct room, a unit's room or a closed one. A moderator can be shown a button that is always refused; check it.

4. The server refuses to let anyone leave a unit's room (`RoomMembershipService.LeaveRoomAsync`, `ManagedSource`).
5. The server lets the only owner leave, and the group then has no owner.
6. A confirmed clear emptied the whole held timeline, also the messages that arrived after the dialog opened and the sends that never reached the server (issue 807).

## Decided

- One reusable confirmation dialog for the four actions, in the look of the existing modals (scrim, Escape and Back close it, focus stays inside, readable by a screen reader). Cancel holds the first focus; Enter never runs a dangerous action by itself.
- The dialog names the conversation and says what happens:
  - Clear: removed for you only, on all of your devices; the others keep it; it cannot be undone.
  - Leave: you no longer see the group and get no more messages from it; to come back somebody has to add you.
  - Dissolve: everybody loses the group and its messages at once; it cannot be undone. This one also needs a tick in "Tôi hiểu, không thể khôi phục" before the button works.
- The request is for the room the dialog was opened for, even when another room is shown when the answer comes. It closes without doing anything when that room goes away or the session ends. The history is cleared up to the last message the user saw when the dialog opened, so a message that arrives meanwhile stays.
- While the request runs the button is busy and a second click does nothing. A refusal shows in the dialog, which stays open; success closes it.
- "Giải tán nhóm" is also in the details pane below "Rời nhóm", and both places show it only to those the server lets do it, by the facts the client holds. A closed room and a unit's room do not show it.
- Shape the dialog so that a later prompt (628) can add a choice "Chỉ mình tôi" / "Tất cả mọi người" to the clear case. Do not add the choice, an empty option or an unused parameter now.
- Vietnamese and English texts; plain words.
- "Rời nhóm" is not shown in a unit's room when the client knows it is one; otherwise the refusal says why in plain words.
- The leave dialog tells an owner, when no other owner is known, that the group will have no leader and that an administrator can appoint one in the web portal. It does not stop them. No server change.
- A clear drops the held rows up to the sequence sent. Sends without a sequence stay, a page asked for before the clear brings nothing cleared back, and another room on screen is left alone (issue 807).

## Definition of done

- [ ] None of the four actions sends a request before the confirmation; tested for each, through the command its button is bound to.
- [ ] Tests for: cancel, Escape, the tick of the dissolve case, another room opened meanwhile, the room removed meanwhile, a message arriving while the dialog is open, double click, refusal, failure without answer.
- [ ] Tests for who sees "Giải tán nhóm": room owner, moderator, member, organization administrator, unit room, closed room, direct room.
- [ ] Headless view tests at desktop width and at 390 px: the dialog is whole on screen, also with the longest text and a long group name.
- [ ] The existing tests that call these commands go through the confirmation; none loses its assertion.

## Constraints

Read `avalonia-client`, `chat-rules`, `csharp-conventions` and `testing`. No server or contract change.

## Verification

Build `app/Nx.Desktop`; run `Nx.UI.Tests` and `Nx.Architecture.Tests`.

## Out of scope

Clearing for everybody (628), undo, deleting single messages, the admin portal.
