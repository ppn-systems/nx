# 532 — A dialog acts on the conversation it was opened for

> **Type:** fix
> **Scope:** ui
> **Depends on:** none (master holds #694); #698 (prompt 531) does the same for the room edit, disappearing-messages, mute and notification-level dialogs
> **Declared paths:**
> - `docs/execution/532-dialogs-keep-their-conversation.md`
> - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/**`
> - `ui/Nx.UI.ViewModels/Workspace/Composer/**`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/{AddRoomMembersModalViewModel,RoomMembersViewModel,RoomBoardViewModel,ActiveRoomViewModel}.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (wiring only)
> - `tests/app/**`

## Findings

1. Several dialogs and panels are filled for one conversation and take the *active* conversation when the user confirms. Opening a notification, or a click in the list where the panel does not cover it, changes the active conversation and leaves the dialog open.
2. **Customer merge** (`OmnichannelMergeViewModel`): `ConfirmMergeCustomersAsync` reads `_room.ActiveRoomId` at the click; only a change *during* the request closes the panel. It is an inline panel in the details pane, so the list stays usable. Customers picked for conversation A are merged into the customer of conversation B. `Rebuild` leaves the current contact out of the candidates only for the conversation it was opened in, so B's own customer can be among the picked ones.
3. **Add members** (`AddRoomMembersModalViewModel`): the list of people already in the room is that of the first room, the request goes to the room active at Confirm. People can be added to a private room by mistake and see what it shows new members.
4. **Assignment picker** (`OmnichannelAssignmentViewModel`): `ToggleCandidateAsync` and `RemoveAgentAsync` act on the active conversation; the candidate marks are rebuilt by `Apply`. Check whether a click can meet marks of the conversation before.
5. **Members pane** (`RoomMembersViewModel`): `SetRoleAsync` and `RemoveAsync` take the active room at the call, for a row that may belong to the room shown before. Check whether rows of the old room can still be on screen, and what a confirmation in between does.
6. **Note and reminder** (`QuickBoardModalViewModel`, `RoomBoardViewModel`), **poll** and **contact card** (composer dialogs): the note, poll or card can be stored in, or sent to, another room than the one it was written for.
7. `ChannelFriendRequestModalViewModel` opens for one conversation and channel account. Check it for the same fault: a request goes to a person outside, from a real account.
8. `CustomerInfoViewModel` leaves editing when another conversation is shown (`ShowRoom`), so it is not affected.

## Tasks

1. One rule for all of them: an action goes to the conversation its dialog was opened for, or it is not sent. Never to another one.
2. Inline panels (merge, assignment picker) close when another conversation is shown, with nothing sent; a chosen selection is dropped.
3. Covering dialogs (add members, note, reminder, poll, contact card, friend request) keep their own conversation id from the moment they open and act on it. If that conversation has left the list, or the right to do it is gone, nothing is sent and the dialog's usual failure is shown.
4. Results are applied to the conversation they belong to: header, drawer and lists of the one on screen change only when it is that one.
5. Rows of the members pane act on the room they were read for.
6. Look for further dialogs of this kind in the declared paths and list each in the PR: affected and fixed, or not affected and why.

## Definition of done

- For every dialog of tasks 2, 3 and 5 a test that opens it for one conversation, makes another active, confirms, and checks which conversation the session was called for, or that it was not called. Each fails on the old code.
- The merge test also covers a change of conversation on the confirm step.
- Existing tests pass; one that pins the old behaviour may be corrected, and the PR names it.
- A table in the PR: dialog, old behaviour, new behaviour, test.

## Constraints

- Skills: `avalonia-client`, `omnichannel`, `chat-rules`, `csharp-conventions`, `testing`.
- No change to a packet, to `server/`, `app/`, `socket/`, a view (`.axaml`) or a text.
- Prompt 531 runs in parallel and owns `EditRoomProfileModalViewModel`, `RoomActionsViewModel`, `RoomDisappearingViewModel`, `RoomManagementViewModel`, `MuteConversationModalViewModel` and `RoomNotifyLevelViewModel`: do not touch them. It passes `cache.FindRoom` as `Func<Guid, ConversationRoomItem?> findRoom`; use the same shape. Keep edits in `ActiveRoomViewModel` to the lines you need.

## Verification

Build and test `Nx.UI.Tests` and `Nx.Architecture.Tests`; build `app/Nx.Desktop`.

## Out of scope

- The message composer's own text and attachments; drafts are kept per room already.
- Closing dialogs because of a sign-out or account switch.
