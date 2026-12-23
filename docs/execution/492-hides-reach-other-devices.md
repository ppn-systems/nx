# 492 — "Delete for me" and "clear history" reach the member's other devices

> **Type:** fix
> **Scope:** chat
> **Depends on:** 488, 494 (494 is pull request 648; both touch different members of the chat server code, merge `origin/master` before you report). 484 runs in parallel and also adds a wire field: keep your hunks in the golden files small.
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/Messages/**`, `contracts/Nx.Contracts.Chat/Rooms/**`
> - `server/Nx.Application/Chat/{RoomPreferenceService,RoomSyncService}.cs`, `server/Nx.Abstractions/{Chat,Realtime}/**`, `server/Nx.Abstractions/Persistence/Chat/**`
> - `server/Nx.Infrastructure/Persistence/Chat/**`, `server/Nx.Handlers/Chat/**`, `server/Nx.Handlers/Realtime/**`, `server/Nx.Host/Composition/ChatComposition.cs`
> - `socket/Nx.Socket/**`, `app/Nx.Shell/Services/{Conversations,Rooms,Session}/**`
> - `ui/Nx.UI.Core/Abstractions/**`, `ui/Nx.UI.Storage/LocalStore/**`, `ui/Nx.UI.ViewModels/Workspace/**`, `ui/Nx.UI.Showcase/**`
> - `tests/**`, `.agents/skills/chat-rules/SKILL.md`

Read the `chat-rules`, `wire-and-handlers`, `postgres-and-tenancy`, `avalonia-client` and `testing` skills first.

## Findings

Read in the code of `origin/master`, not reproduced. Confirm each with a failing test first.

1. A member uses the app on a phone and a desktop. On the phone they delete a message for themselves (`HideMessageForMeAsync`) or clear a room's history (`ClearRoomHistoryAsync`). `RoomPreferenceService` stores it and publishes nothing, so the open desktop keeps showing the messages.
2. It does not heal later. `SyncRoom` leaves hidden and cleared messages out of its answer, and says nothing about them. `RoomSyncSessionService.LoadMessagesAsync` removes stored rows only when `HasMore` is true. So the desktop shows the messages from its local store after a restart too, although the member believes they are gone. This is a privacy problem on a shared computer.
3. Clearing the history leaves `room_member.mention_count` as it was, so a room without messages can still show a mention badge. `MarkRoomRead` recounts it and already respects `cleared_before_seq`.

## Tasks

1. The answer to `SyncRoom` tells the client what this member no longer sees: the sequence up to which the history is cleared, and the ids of the messages the member hid. The client removes them from its local store in the same store transaction that applies the messages. Suggested shape, no cursor and no migration: the client sends the lowest sequence it has stored for the room, and the server returns the hidden ids from there up; repeating it is harmless. If there are more ids than one reply may carry (set a bound), the client replaces its local copy, as it does for `HasMore`.
2. After a hide or a clear that changed something, the server tells the member's own connections with one new `RoomListChangeKind`; no other member learns of it. The device then syncs that room if it holds any of it, updates the open timeline, the last-message preview and the badges, and keeps the scroll position and a draft.
3. The device that did the action ends in the same state and does not flicker or load the room twice. A second push for the same change does nothing.
4. Clearing recounts `mention_count` in the same statement or transaction.
5. A device that was offline catches up at its next room load or its next sign-in, also for rooms that are not opened: a stored message that the member hid or cleared must not come up in local search, the preview or a quote of the stored copy after the first sync of that room. Say in the PR what happens to a room the member never opens on that device, and until when.
6. Update the `chat-rules` skill where it lists what sync carries.

## Constraints

- `WireProtocol.Version` stays 1 (no release yet); the golden files change as the skill describes.
- No migration. If you find that one is needed, stop at that point and say why in the PR.
- `SyncRoom` keeps its number of database round trips. Check with `EXPLAIN` on 10,000 messages and 1,000 hidden ones that the new read uses an index and is bounded.
- Nothing about hidden or cleared messages goes to other members, logs or push notifications.
- Channel (omnichannel) rooms keep their present behaviour.

## Definition of done

- [ ] PostgreSQL tests: sync returns the cleared sequence and the hidden ids of the caller only; another member and a second organization see nothing of it; the bound; `mention_count` after a clear, with mentions below and above the cleared sequence
- [ ] A two-connection test through the socket: device A hides, then clears; device B of the same member gets the push and its next sync removes the rows; a connection of another member gets nothing
- [ ] Client tests with the SQLite store: rows disappear after a sync that brings no new message, after a restart, and from local search; an unchanged room keeps its rows
- [ ] View-model tests: an open timeline drops the rows, keeps the scroll position and the draft; the acting device loads nothing twice
- [ ] The PR lists which new tests fail on `master`
- [ ] Every command below exits `0`

## Verification

Build and test the test projects of the changed code (contracts, server, socket, app) and `tests/architecture/Nx.Architecture.Tests`, and build `app/Nx.Desktop`, as `AGENTS.md` describes. Tests that need PostgreSQL run in CI; run them against a local PostgreSQL as well if one is available, and say which ran.

## Out of scope

- Undo of a hide or a clear; hiding messages in channel conversations; erasing files that were downloaded to the device.
