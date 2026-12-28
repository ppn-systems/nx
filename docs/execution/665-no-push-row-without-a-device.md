# 665 — No push row for a member without a device

- **Type:** perf (server)
- **Scope:** the statements that write `notification_outbox`
- **Depends on:** nothing. Prompt 660 deletes unused code and prompt 664 (PR #873) changes `deploy/` and the migration runner at the same time.
- **Declared paths:** `server/Nx.Infrastructure/Persistence/Chat/`, `server/Nx.Infrastructure/Persistence/Omnichannel/`, `server/Nx.Infrastructure/Persistence/Identity/`, `server/Nx.Infrastructure/Persistence/Push/`, `server/Nx.Abstractions/Persistence/Chat/IRoomTimelineStore.cs` (summary only), `tests/server/Nx.Application.Tests/`, `tests/server/Nx.Host.Tests/`

## Findings

- `RoomMessageAppendSql.FanOutMessage` writes one `notification_outbox` row for every recipient, under the lock of the room. A trigger sends one `nx_push` notification for each row. `Nx.FCM` then claims each row, finds no device and closes it, and retention deletes it later.
- A member who uses only the desktop app has no push device unless WNS is configured. In a channel of 200 such members one message costs 199 inserts, 199 notifications, 199 claims, updates and deletes for nothing. `PostgresRoomBoardStore` uses the same statement for reminders.
- `CustomerPushSql.ListMessageRecipients` and `ListAssignmentRecipients` have the same gap.
- `AnnouncementSql.ListPushRecipients` already asks for an active device. `ix_push_device_member_active` (organization, member, where not invalidated) serves that question.

## Decided

1. A row is written only for a member with an active push device (`invalidated_at IS NULL`) of the same organization, in the chat fan-out, for reminders and for both customer pushes. The same condition as for announcements, written once if that stays readable.
2. Whether the session of the device still lives is decided at delivery, as today (`ListActiveDevicesForMembers`). Nothing changes there.
3. A device registered after the message gets no push for it. That is meant.
4. Mentions, mention counts, unread counts and realtime events do not depend on the device and do not change.
5. No migration, no change of the wire, of `Nx.FCM` or of the number of round trips under the room lock.

## Definition of done

- Tests against PostgreSQL, for a chat message, a mention, a reminder, a customer message and an assignment: a member with an active device gets one row; without a device, with an invalidated one, and with a device only in another organization, none. The mention and its count are stored for a member without a device.
- The existing tests that count rows give their members a device in the fixture where they are about the rows; none loses an assertion.
- The PR body shows `EXPLAIN (ANALYZE, BUFFERS)` of the fan-out for a room of 200 members with no device and with 200 devices, before and after, in an organization of a few thousand members, and the time of the statement. If the new plan reads the whole device table, fix the statement.
- The statement count guard of the send path is unchanged.

## Constraints

- Every read names `organization_id` (`SqlTenantIsolationGuardTests`).
- Look for code or tests that use the outbox as a list of recipients for anything but a push. If something does, stop and raise it.

## Verification

`Nx.Application.Tests` with a PostgreSQL of your own, `Nx.Host.Tests`, the tests of the push satellite, `Nx.Architecture.Tests`.

## Out of scope

The trigger, the push worker, retention, the desktop notifications of the app itself.
