# 496 — A member who may not post sees that, instead of being refused after typing

> **Type:** fix
> **Scope:** client chat
> **Depends on:** 494 (on `master`)
> **Declared paths:**
> - `ui/Nx.UI.Core/Models/**` (a new rule file only), `ui/Nx.UI.Core/Resources/**`
> - `ui/Nx.UI.ViewModels/Workspace/Composer/**`, `ui/Nx.UI.ViewModels/Workspace/Rooms/{ActiveRoomViewModel,RoomPresenceViewModel}.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/{MessageActionPolicy,MessageOperations,ShareMessageModalViewModel,MessageForwarder,TimelineEntryProjector}.cs`
> - `ui/Nx.UI.Components/Views/Composer/**`, `ui/Nx.UI.Showcase/**`
> - `tests/app/**`

484 and 492 run in parallel and also edit the timeline files: keep your hunks small, and merge `origin/master` before you report.

Read the `avalonia-client`, `chat-rules` and `testing` skills first.

## Findings

Read in the code of `origin/master`, not reproduced. Confirm with a failing test first.

1. A group owner or moderator can switch off "members may send messages" (`RoomManagementViewModel.AllowSendMessages`). The server then refuses a send and, since 494, an edit from a plain member (`RoomAuthorizer.CanPostUnderRoomPolicy`).
2. The client knows this: `ConversationRoomItem` carries `MemberPermissions` and `MyRole`. But only the management pane reads `RoomMemberPermissions.SendMessages`. `MessageComposerViewModel.IsComposerVisible` checks the oversee mode only, so the member gets the full composer, types or picks files, and is refused after sending.
3. `MessageActionPolicy.CanEdit` offers "edit" on the member's own messages there, and the share dialog offers such a room as a target.

## Tasks

1. One pure rule in the client says whether the signed-in member may post in a room. It mirrors the server rule for the room part (kind, role, `SendMessages`) and names the server method in a comment. Every place below uses it; nothing repeats it.
2. In a room where the member may not post, the composer's place shows one line that says only the group's administrators can send messages, in both languages, on desktop and phone, readable by a screen reader. No input box, attachment, sticker, quick poll or quick contact action is offered, a pasted or dropped file does nothing, and no typing signal is sent.
3. "Edit" and "reply" are not offered in such a room; recall, copy, reactions and read receipts stay as the server allows them. An edit or reply that is open when the right is taken away ends without losing typed text.
4. The share and forward dialogs leave such rooms out.
5. A change arrives live in both directions, when the switch or the member's role changes. The draft of the room is kept and comes back with the composer.
6. Messages held on the device for such a room stay visible with the state they have today.

## Constraints

- No server, contract or socket change. The server stays authoritative; the refusal text for a race stays.
- Channel (omnichannel) rooms, oversee mode and direct rooms behave as today. A direct room the other member closed to strangers is not covered: the client does not know that setting.
- Vietnamese IME: no control swap while a composition is running may lose text; see the skill.

## Definition of done

- [ ] A table test of the rule: kind × role × flag
- [ ] View-model tests: composer hidden and shown by a live change, draft kept, edit and reply gone, open edit ended, share targets, no typing signal, no paste or drop
- [ ] A headless view test of the line in both languages and in both widths, and one picture of each width in the PR
- [ ] The PR lists which new tests fail on `master`
- [ ] Every command below exits `0`

## Verification

Build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`, and build `app/Nx.Desktop`, as `AGENTS.md` describes.

## Out of scope

- The other member rights of a group (pin, name and picture, notes); a time limit on edits; telling the client whether a direct message is accepted.
