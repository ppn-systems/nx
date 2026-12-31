# 774 — The device keeps the newest messages of a room, not all of them

> **Type:** perf
> **Scope:** ui storage
> **Depends on:** none. 751, 761, 762, 764, 765 and 772 run beside this one and change no file under `ui/Nx.UI.Storage/LocalStore`.
> **Declared paths:**
> - `ui/Nx.UI.Storage/LocalStore/**`
> - `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs` (comments only, if the rule belongs there)
> - `tests/app/Nx.UI.Tests/**`

Read the `avalonia-client`, `chat-rules`, `identity-and-privacy`, `csharp-conventions` and `testing` skills first.

The owner decided on 2026-12-31: the device keeps about the newest 400 messages of each room. Nothing a member sees changes.

## Findings (read at `7c3ff064`)

1. Nothing limits how many messages of a room stay on the device. Pushes and small syncs only add rows; only a sync with a large gap replaces a room's rows with its newest page.
2. The app reads the newest `RoomSyncSessionService.CachedMessageLimit` = 200 rows of a room, plus as many as are hidden or dropped (`UnstoredMessages.LoadOverAsync`). It pages older messages from the server and does not store them. So a row beyond these is never shown.
3. A measurement on a PC with 100,000 messages: 327 MB of file; purging and clearing grow with the number of rows.
4. `LocalStoreWorkQueue` runs one item at a time. The room list waits for whatever is ahead of it, and `DisposeAsync` waits for every queued item. The data of an account must close in time (D17).

## Design

- **Keep 400 sequenced rows per room** (`room_seq > 0`), the newest by `room_seq`. One constant, with a comment that it must stay well above `CachedMessageLimit`; a test compares the two.
- **Trim once per opened store, after it is open**, as small items of the work queue, each its own transaction of a bounded number of rows. The first room list and the first room must not wait for it: start it so that reads queued at the start go first, and let other items run between two batches. It ends early, without an error to anyone, when the store is disposed or the write fails; the next open goes on.
- **Not while the app runs on**: a room on screen may show rows that a later trim would remove, and a sync asks about hidden messages only down to the oldest stored row (`HeldRows.Lowest`). Say so in one comment.
- **What a trim keeps:** rows with `room_seq = 0` (not confirmed by the server); drafts; the sync cursor (`room_sync_state`) of the room; the room's preview; the paths of files the member saved. A replaced room already keeps those paths by `StampSavedAttachmentRoomAsync`; do the same, in the same transaction, before the rows go.
- **Expired and hidden rows** keep their own rules. An expired row that is still stored does not count towards the 400.
- The file does not get smaller by itself, because the store never vacuums; free pages are used again. Do not add a vacuum here.

## Tasks

1. The trim in `SqliteLocalWorkspaceStore`, with a query that uses the index on room and sequence (show the query plan in the PR).
2. `InMemoryLocalWorkspaceStore` lives as long as the process and loads nothing at the start, so it needs no trim. Leave it, and say so where the contract is described.
3. Check every reader of `messages` in the store and every caller of `LoadMessagesAsync` and `GetRoomSeqsAsync` for one that needs more than the newest 400 rows. If there is one, open a `blocked` issue instead of choosing.

## Constraints

- No schema change and no new schema version: an older app must open the file as before.
- No message text, id or path in a log.
- The rule about the newest page (`replaceRoomMessages`) and all removals stay as they are.

## Definition of done

- [ ] A store with rooms of 0, 399, 400, 401 and 1,500 messages, internal and customer rooms: after opening and the trim, at most 400 sequenced rows remain, the newest ones, in every room
- [ ] A room with unconfirmed rows, a draft, a saved file on a trimmed message, a quote of a trimmed message and expired rows: each kept or removed as the design says; the cursor and the room list are the same before and after
- [ ] A change to a trimmed message that a sync brings (a reaction, an edit, a recall) does no harm: the newest 200 rows load as before
- [ ] A read queued right after opening a store with 20,000 surplus rows is answered before the trim is done; disposing during the trim returns after at most one batch
- [ ] A cut in the middle of a trim (dispose, a failing write) leaves a whole store, and the next open finishes
- [ ] The tests fail without the change
- [ ] Every command below exits `0`

## Verification

Build `ui/Nx.UI.Storage` and `app/Nx.Desktop`; build and test `tests/app/Nx.UI.Tests` (in parts by filter if one process runs out of memory) and `tests/architecture/Nx.Architecture.Tests`. Give the time of one batch and of a whole trim of 20,000 rows on this machine in the PR.

## Out of scope

- A smaller row format, another table layout, a vacuum, another database engine, and offline search.
