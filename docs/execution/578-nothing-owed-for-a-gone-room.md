# 578 — Nothing is owed or pushed for a room that is gone

> **Type:** fix (internal chat, push)
> **Scope:** the push claim on the server and the read marks of the app, for a room that was deleted or that the member is no longer in
> **Depends on:** PR 744 (prompt 571) for the server's answer to a deleted room. Start from `origin/master`; if 744 is not merged yet, the coordinator tells you when it is, and you merge `origin/master` once.
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Push/`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/RoomReadMarker.cs`
> - `tests/server/Nx.Application.Tests/`
> - `tests/satellites/`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/578-nothing-owed-for-a-gone-room.md`

## Findings (by reading)

1. `PushSql.ClaimPushJobs` leaves out the rows of an announcement that was withdrawn or ended, but not the rows of a room that was deleted, nor those of a member who has left or was removed from the room since the row was written. The phone then shows a notification for a room the member cannot open. It holds ids and a reason only, no text; the harm is a wrong alert, not a leak. A retry can bring such a row back minutes later.
2. Rows that are never claimed end by themselves: `ExpireStalePushJobs` fails pending rows older than the maximum age.
3. `RoomReadMarker.SendAsync` clears what is owed only on `Ok`. After 571 the server answers `NotFound` for a deleted room, and a member who left or was removed is refused as well. The position stays owed, and every later event in any room (`SendOwed` goes through all marks) sends it again, at most once per 6 seconds and once more each time the app leaves the front, for as long as the workspace lives.
4. Marks are kept in `_marks` for the life of the workspace. An entry with a running load must not be replaced by a new one: `EndLoading` counts `Loading` down on the entry `BeginLoading` counted up.

## Tasks

1. Claim: a row with a `room_id` is claimed only while the room is not archived and the member still has their row in `room_member`. Confirm first, by reading every insert of `notification_outbox` with a `room_id` (message append, reminder due), that each recipient is a member; if one is legitimately not, say so in the PR and keep that reason deliverable. Rows of announcements and customer conversations are untouched. Keep the claim on its pending index and read rooms and memberships by key.
2. Read marks: an answer that is final for this position (the room is not found, or the member may not read it) ends what is owed up to the position that was sent, without marking the room read and without touching the unread count shown. Which `OpStatus` values are final you decide from what the server answers for internal rooms and for customer conversations; `Unavailable`, `RateLimited` and every other transient answer keep the position owed as today. A newer position that came while the request ran stays owed and gets its own answer. A member who is added to the room again is marked read as usual by the next message they see.
3. Nothing else of the marker's timing changes.

## Definition of done

- On PostgreSQL: a due row of a deleted room, and of a member removed from the room, is not claimed; the same row of a live room and member, an announcement row and a customer conversation row still are; a second organization's rows are unaffected. A due row that is left out does not take the place of another within the claim limit. Each added condition fails a test when removed.
- The left out rows end as `failed` / expired by the existing sweep (test, or name the existing one that shows it).
- App: after a final refusal, no further `MarkReadAsync` for that position goes out, however many events follow and when the app leaves the front; after `Unavailable` it goes out again as today; a newer owed position is still sent; after a refusal a new message in a room that is back is marked. The unread count shown does not change through the refusal.
- Customer conversations: the same through the omnichannel path.

## Constraints

- No migration, no wire change, no new log line with ids beyond what is logged now.
- No retry loop, no timer beyond the existing one.

## Verification

- `tests/server/Nx.Application.Tests`, the FCM satellite's tests, `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`; state what needs Docker and did not run.

## Out of scope

- Withdrawing a notification that a phone already shows.
- Deleting outbox rows when a room is deleted.
