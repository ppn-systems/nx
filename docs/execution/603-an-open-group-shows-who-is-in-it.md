# 603 — An open group shows who is in it now

> **Type:** fix (internal chat)
> **Scope:** members, their count, their roles and the member's own rights in an open group follow a change made by somebody else
> **Depends on:** nothing. Start from `origin/master`.
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/`
> - `server/Nx.Abstractions/Realtime/`, `server/Nx.Application/Chat/`, `server/Nx.Application/Identity/OrganizationUnitService.cs`
> - `server/Nx.Handlers/Realtime/`, `server/Nx.Host/Composition/` (wiring only)
> - `socket/Nx.Socket/`, `app/Nx.Shell/Services/`
> - `ui/Nx.UI.Core/Abstractions/`, `ui/Nx.UI.ViewModels/Workspace/Rooms/`, `ui/Nx.UI.ViewModels/Workspace/SessionEvents/`, `ui/Nx.UI.ViewModels/Workspace/Composer/` (the mention list only)
> - `ui/Nx.UI.Showcase/` (only if an interface member forces it)
> - `tests/contracts/`, `tests/server/`, `tests/socket/`, `tests/app/Nx.UI.Tests/`
> - `docs/execution/603-an-open-group-shows-who-is-in-it.md`

## Findings (by reading)

1. Join, add, leave (`RoomMembershipService`), remove and set role (`RoomModerationService`), an accepted invitation, and a change of a unit's members (`OrganizationUnitService.ChangeUnitMembersAsync`) tell only the member concerned. Everybody else with the group open keeps the old count, list and mention list until they open it again: a newcomer cannot be mentioned, somebody who left still can.
2. The app reloads the members of the open room only on a system message (`RoomSessionEvents.OnSessionMessageReceived`), and only the portal's room administration writes those.
3. `ActiveRoomViewModel.ShowRoomChange` gets the new `MyRole` and does not use it: `CanManageActiveRoom` is set only in `ShowDetails`. A member made moderator gets no controls, and one who was demoted keeps them, until the room is opened again. `ShowCount` also takes the old list's length.
4. `NotifyRoomMembersMetadataUpdatedAsync` sends one push per member, and each makes that client sync its whole room list. That is too heavy for every join of a large channel.

## Decided

- A new unsolicited event with the room's id and nothing else (`RoomMembersChangedEvent`, the next free opcode of the chat range), sent once to the room's group, as a message is, after each of the writes in finding 1 that changed something. A change of several members in one command sends one event. It names nobody and gives no reason.
- The app reacts only when that room is open: it reloads the members, waiting a short time first so that a burst makes one reload, and one more when an event arrives during it. For another room it does nothing; opening it loads as today.
- After a reload the count, the rows, the mention list and the rights follow. The member's page in the drawer and what they are typing stay.
- `CanManageActiveRoom` and what hangs on it come from `room.MyRole` in one place, used on opening and on a change.
- The member who caused the change does not reload twice: their own command already reloads.
- The portal's paths keep their system message and need no second event if it already covers them; say which you chose.

## Definition of done

- Host tests over the real socket: for each write, a second member of the room gets one event, a member of another room and another organization get none, the one who left gets none, and a write that changed nothing sends none.
- App tests through the real session with the fake socket: count, list, mention list and rights change without reopening; ten events make at most two loads; an event for a room that is not open loads nothing; an answer that arrives after another room was opened changes nothing there; promoted and demoted.
- A failure to send is logged as the other pushes are and never fails the write.
- Each rule fails a test when taken out.

## Constraints

- D9, D17. No migration, no added read on the server. The packet version rule of the skill `wire-and-handlers`.
- Another prompt in flight (588) adds an event to the omnichannel range: golden files may conflict, keep both.

## Verification

- `tests/contracts/Nx.Contracts.Tests`, `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/socket/Nx.Socket.Tests`, `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`; say what needs Docker.

## Out of scope

- "X joined the group" lines in the conversation. Whom the server accepts as a mention. A moderator for unit groups.
