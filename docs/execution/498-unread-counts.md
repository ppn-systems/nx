# 498 — Unread and mention counts are right after a concurrent mention and after "delete for me"

> **Type:** fix
> **Scope:** server chat
> **Depends on:** 492 (on `master`; it changes the same statements)
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Chat/{RoomTimelineSql,PostgresRoomTimelineStore,MessageMutationSql,PostgresMessageMutationStore,RoomPreferenceSql,PostgresRoomPreferenceStore}.cs`
> - `server/Nx.Infrastructure/Persistence/Retention/{RetentionSql,PostgresRetentionStore}.cs`
> - `server/Nx.Infrastructure/Persistence/OrganizationDbSession.cs`
> - `server/Nx.Abstractions/Persistence/Chat/**` (comments only)
> - `tests/server/**`, `.agents/skills/chat-rules/SKILL.md`

Read the `chat-rules`, `postgres-and-tenancy` and `testing` skills first.

## Findings

1. `RoomTimelineSql.MarkRoomRead` counts the mentions in the statement that updates `room_member`. The count uses the snapshot taken before the wait for the row lock. A send that mentions the member and commits during that wait is overwritten: the badge is lost until the next mark-read. The review of pull request 652 reproduced the same shape in the clear statement on PostgreSQL 16; for `MarkRoomRead` it is read in the code only. `MessageMutationSql.LockMentionTargets` with `RecomputeMentionCounts` shows the shape that works.
2. A message the member deleted for themselves still counts as unread, and as an "@all" mention, in `RoomTimelineSql.SyncRooms` (`unread_capped`, `all_mentions_capped`), although the preview in the same statement leaves it out. `MarkRoomRead` and `RecomputeMentionCounts` count a mention in such a message too.

3. 492 gave the clear and the hide this shape (`RoomPreferenceSql.LockRoomMember`, `CountOwnMentions`), with two round trips, because `OrganizationDbSession` sends only one command with the tenant setup and was outside its paths.

Confirm 1 and 2 with a failing test first. If 492 already fixed a part, say so and leave it.

## Tasks

1. `MarkRoomRead` locks the member's row, then updates and counts with a fresh snapshot. Lock order against a send, a recall, a clear and the retention purge stays free of deadlocks; name the order in a comment.
2. One predicate says which mentions count (after the read and the cleared position, not recalled, not ended, not hidden by the member). Mark-read, recall, retention, hide and clear share it as one SQL constant; start from `CountOwnMentions`.
3. The two capped counts of `SyncRooms` leave the member's hidden messages out.
4. Mark-read sends the lock and the update in one round trip. If `OrganizationDbSession` needs to take a second command in its first batch for that, add it there once, and let the clear use it too.

## Constraints

- No migration, no wire or client change. Every statement stays scoped by `organization_id`.
- No additional round trip for mark-read or the room list: batch the statements.
- `SyncRooms` stays about as fast as today for a member who hid nothing, and bounded for one who hid thousands: show both plans.

## Definition of done

- [ ] PostgreSQL tests: a mention committed while mark-read waits for the row is counted (two connections and a held transaction, no delay); hidden unread message, hidden mention and hidden "@all" in the list, after mark-read, after a recall and after a purge; another member and a second organization are unchanged
- [ ] The existing statement-count and read-cost tests pass without a raised limit
- [ ] The in-memory store doubles agree with the SQL
- [ ] The PR gives `EXPLAIN (ANALYZE, BUFFERS)` of `SyncRooms` before and after, with 200 rooms and with 5,000 hidden messages, and lists which new tests fail on `master`
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests` and `tests/architecture/Nx.Architecture.Tests`, as `AGENTS.md` describes. Tests that own a container run in CI: read their result there before you report.

## Out of scope

- How the client computes counts between two room lists; push notifications; the unread count of customer conversations.
