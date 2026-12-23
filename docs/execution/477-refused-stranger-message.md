# 477 — A message refused by a stranger stays in its room

> **Type:** fix
> **Scope:** ui
> **Depends on:** nothing (476 is on `master`)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Composer/ComposerSender.cs`, `ui/Nx.UI.ViewModels/Workspace/Composer/MessageComposerViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/ActiveRoomViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomPeerRelationshipViewModel.cs`
> - `tests/app/Nx.UI.Tests/**`

Read the `avalonia-client` and `chat-rules` skills first.

## Findings

Read on `master` at 267f0391, not reproduced. `ComposerSender.SendComposerAsync` clears the text box and the stored draft, then sends. For a text message that a stranger's room refuses for good it only calls `_room.MarkStrangerMessageBlocked()`:

- the room shown when the answer arrives gets the notice, whichever room it is;
- `Show` is not called and the text is not put back, so what the member typed is gone, also when the room was not changed. Every other refused message stays in its room's timeline as failed, and so does a message with a file to the same stranger.

`MessageTimelineViewModel.SendAgainAsync` does it right: notice only when the room is open, and the row is settled in every case.

## Tasks

1. Reproduce both with tests first.
2. A text message refused in a stranger's room is shown as a failed message in that room, like any other refusal, whether the room is still open or not. The notice appears only when that room is the open one.
3. `MessageComposerViewModel._time` is read only in the constructor since 476: drop the field and pass the parameter.

## Constraints

- No change to what the server is asked, to late replies, internal notes or messages held on the device.
- A room the member left or deleted meanwhile keeps nothing, as now.
- No message text in logs. No new user text.

## Definition of done

- [ ] Test: refused with the room still open: the notice shows and the failed row with its text is in the timeline
- [ ] Test: refused after a change to another stranger's room: that room shows no notice; the first room has the failed row when it is opened again
- [ ] Both fail on `master`; the existing stranger test still passes unchanged
- [ ] Every command below exits `0`

## Verification

Build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests` as `AGENTS.md` describes.

## Out of scope

- The timeline (prompt 475 runs at the same time), and the wording of the notice.
