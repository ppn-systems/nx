# 810 — A disappearing message leaves the device on time, and the store loses its dead members

> **Type:** fix
> **Scope:** `ui`
> **Depends on:** nothing open. In parallel: 809 (`ChannelFriendInviteSessionService` and its test) and 798 (server); keep out of their files. If 809 merges first, merge master.
> **Declared paths:** `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs`, `ui/Nx.UI.Core/Models/StoredMessage.cs`, `ui/Nx.UI.Storage/LocalStore/**`, `app/Nx.Shell/Services/{Composer,Timeline,Omnichannel,Rooms,Session}/**`, `tests/app/Nx.UI.Tests/**`

## Context

Leftovers of the stored workspace (763) and of messages that lose their file (796).

## Findings

Read at `649e92f9`.

- `StoredMessage(Message, ModSeq, ExpiresAtUnixMs)` carries the expiry beside `ChatMessageItem.ExpiresAtUtc`. The purge and every read look at the column only. Seven callers pass a literal 0. For three of them the message can have an end:
  - `ChatReactionSessionService.cs:84`: a reaction writes the row again with 0. The end that was stored before is lost, so **a disappearing message somebody reacted to stays on the device** and shows again without a connection.
  - `ChatMessageSendService.cs:199` and `AttachmentSessionService.cs:237`: the member's own message. Check whether the reply names the end; `KeptMessage.ExpiresAtUnixMs` may be the source.
- `ReplaceRoomsAsync` and `ApplyRoomSyncAsync` without `RoomRemovals` have no caller in `app/` or `ui/`; only tests and pass-through members use them.
- `ApplyConversationSyncAsync` (`SqliteLocalWorkspaceStore.Messages.cs:253`, and the in-memory store) notes a file removed below the stored rows on **every** sync that names it, and looks through the whole store for the file each time. Up to the cursor it was learned before.

## Tasks

1. A stored message ends when its `ExpiresAtUtc` says so. Prefer one source: take the end from the message and drop the third parameter, so that no caller can forget it. Where the member's own message has no end yet, it gets the one the server gave; if the reply does not name it, say so in the PR and leave the row to the next sync, which must bring it.
2. Rows stored wrongly by an earlier version are repaired without a schema change if the payload already holds the end; otherwise say why not.
3. Remove `ReplaceRoomsAsync` and the `ApplyRoomSyncAsync` overload without removals from the interface, both stores and the pass-through classes. Tests move to the member the app uses. No assertion about privacy, tenancy or a fixed bug goes; one that only tested the removed member may.
4. A removal below the stored rows is looked up once: only for `ModSeq` above the stored cursor, in both stores.

## Constraints

- No schema change, no new query on the way to the first screen.
- Behaviour of the room sync, the cursor and the cap of stored messages stays.

## Definition of done

- [ ] Both stores: a disappearing message that got a reaction, one the member sent and one with a file are gone after their end, from the reads and from the table, also after a restart. The tests fail without task 1.
- [ ] Both stores: the same removal synced twice releases once.
- [ ] No caller passes an end by hand; the removed members are named nowhere.
- [ ] All parts of `Nx.UI.Tests` and the architecture tests pass; a draft pull request with a green `CI gate`.
