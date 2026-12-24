# 565 — A reminder of an internal room notifies the room at its time

> **Type:** feat (chat)
> **Scope:** due reminders fired by the Host, their timeline line, push and in-app notice; date and time choice and editing in the app; the D13 amendment
> **Depends on:** 556, 557, 559 and 564 (all merged). Prompts 560 (PR 731), 562 (PR 733) and later 561 run at the same time. Shared with them: both client resx files, `LocalizationService.Strings.cs`, the Showcase session, `ui/Nx.UI.ViewModels/Shell/` and `Workspace/`, `server/Nx.Host/Composition/` and the test projects. Keep edits there additive and, after a merge of `master`, keep both sides.
> **Declared paths:**
> - `AGENTS.md` (D13 only)
> - `.agents/skills/chat-rules/SKILL.md`
> - `contracts/Nx.Contracts.Chat/Messages/RoomSystemEventCodes.cs`
> - `server/Nx.Domain/Chat/`
> - `server/Nx.Abstractions/Chat/`
> - `server/Nx.Abstractions/Persistence/Chat/`
> - `server/Nx.Application/Chat/`
> - `server/Nx.Infrastructure/Migrations/Scripts/0048_reminder_due.sql`
> - `server/Nx.Infrastructure/Persistence/Chat/`
> - `server/Nx.Host/Reminders/` (new)
> - `server/Nx.Host/Composition/`
> - `server/Nx.Host/Internal/Logging.cs`
> - `satellites/Nx.FCM/Payload/PushPayloadBuilder.cs`
> - `app/Nx.Shell/Services/Session/WorkspaceModelMapper.cs`
> - `ui/Nx.UI.Core/Models/`
> - `ui/Nx.UI.Core/Services/IncomingNotificationPolicy.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.Showcase/`
> - `ui/Nx.UI.ViewModels/Workspace/`
> - `ui/Nx.UI.ViewModels/Shell/`
> - `ui/Nx.UI.Components/Views/Details/BoardPaneView.axaml`
> - `ui/Nx.UI.Components/Views/Details/BoardPaneView.axaml.cs`
> - `ui/Nx.UI.Components/Views/Workspace/QuickBoardDialogView.axaml`
> - `ui/Nx.UI.Components/Views/Workspace/QuickBoardDialogView.axaml.cs`
> - `tests/server/Nx.Server.TestDoubles/`
> - `tests/server/Nx.Application.Tests/`
> - `tests/server/Nx.Host.Tests/`
> - `tests/satellites/Nx.FCM.Tests/`
> - `tests/app/Nx.UI.Tests/`
> - `docs/deploy/push-providers.md`
> - `docs/execution/565-reminders-that-notify.md`

## Findings (line numbers of master 12c0eef2; master is now e9e130e1)

1. The owner approved on 2026-12-24 to extend D13 with reminders that really notify, and with real polls (a prompt of their own). Internal rooms only.
2. Nothing fires. `room_board_item.due_at` (`0001_baseline.sql:434-452`; kind 2 is a reminder; no index on it) is stored and listed (`RoomBoardSql.cs`), and no worker, satellite or client timer reads it.
3. Both clients send "now + 2 hours" with no choice (`RoomBoardViewModel.cs:141`, `QuickBoardModalViewModel.ConfirmAsync`), never edit (`Guid.Empty`), and `RoomBoardViewModel.ReloadAsync` drops the due time. A content-only item passes the client check and the server refuses it (`ChatDomainPolicy.TryNormalizeBoardItem` needs a title).
4. The server does not check the due time (`RoomBoardService.UpsertRoomBoardItemAsync`). Its reply to an edit of another member's item names the editor as author (`PostgresRoomBoardStore.UpsertRoomBoardItemAsync` passes `item.AuthorName` to the reader).
5. `RoomAuthorizer.CanManageBoardItems` (`RoomAuthorizer.cs:244-264`) refuses a closed room and ignores `ArchivedAt`, and the board service does not ask for an active room, so an archived room's board is writable. It also ignores the post policy, and nothing on the board path asks whether a direct message is allowed (`RoomSendPrecheckSql.GetDirectMessageAllowedForRoom`, which a send checks): a reminder would let a member alert people they may not write to.
6. `PostgresRoomAdministrationStore.AppendEventAsync` (`:479-531`) appends a System message under the locked room row with `RoomMessageAppendSql.AllocateSeqAndInsertMessage`. The body is a code from `RoomSystemEventCodes`; `sender_id` must be a member.
7. `notification_outbox` needs `room_id` and `seq` (or another subject, `0042_announcement.sql`). `PushPayloadBuilder.Build` sends every reason but the announcement (and 556's two) as `kind=chat` with room and seq, which 555 opens as that room. So a push that carries the sequence of the reminder's line needs no outbox column, payload key or client parser change.
8. The claim (`PushSql.ClaimPushJobs`) checks neither membership nor mute, and `ExpireStalePushJobs` fails a row due more than 1 hour ago. So the rows are written when the reminder fires, not when it is made.
9. Room fan-out skips a member whose `MutedUntil` is ahead (`MessageFanOutPlan.Create`); `NotificationPolicy.EvaluateReason` with `isMentionAll` gives a reason to every level but `None`. There is no do-not-disturb or quiet-hours setting anywhere.
10. `@all` in a room of `LargeChannelMemberThreshold` (500) members or more is for moderators, owners and organization admins (`RoomAuthorizer.CanMentionAll`). A reminder reaches as many people.
11. A client treats a System message as silent: `IncomingNotificationPolicy.ShouldNotify` returns false, `RoomList` suppresses it, and `WorkspaceModelMapper` (`:55-56`) keeps only the translated text, so the code is lost. A line whose sender is me is `IsMine`, which `TimelineRowIntake` (`:152`) never announces: without a case of its own the creator hears nothing.
12. Desktop has no push. A live `RoomTimelineEvent` is its only signal, so no new packet is needed. The board list already carries `DueAtUnixMs`; "past" follows from it.
13. An upsert with an id that no longer exists inserts it again (`RoomBoardSql.UpsertRoomBoardItem`), so saving an edit after somebody deleted the item would bring the reminder back.
14. `AnnouncementWorker` (`server/Nx.Host/Announcements/`) is the pattern: one pass at start and every 10 s, per organization, `TimeProvider` injected, started by `HostWorkers`, which also holds `runtime.RealtimePublisher`.

## Decisions

- **Who:** every member of the room at the time it fires, as group reminders of common chat apps do. A muted room or notify level "none" is respected; "mentions only" still notifies. The creator is notified even if muted or set to "none", because they asked for it. A creator who left gets nothing; the reminder belongs to the room and still fires for the others, also when the creator is disabled or erased.
- **Timeline:** one System line with the new code `reminder.due`, sender = creator. It holds no title (a System body is a code). It is the lasting trace for a desktop that was off. It counts no unread and no preview.
- **Exactly once in effect:** marking the reminder fired, the line and the outbox rows are one transaction. The live event follows the commit and is best effort; push stays at-least-once as today.
- **Late:** a reminder found more than 1 hour after its time is marked fired and nothing else happens (the push age limit).
- **Closed or archived room:** marked fired silently; reopening does not fire it.
- **No repeating reminders, no snooze.**

## Tasks

1. **Data.** Migration 0048: `room_board_item.fired_at timestamptz NULL` and a partial index on `(organization_id, due_at)` for reminders not yet fired.
2. **Rules.** A reminder needs a due time later than now; a note stores none. An unchanged past time is accepted on an edit (the title of a fired reminder can be corrected). A changed due time clears `fired_at` in the same statement, so a fired reminder can be set again. In a room at or above the `@all` threshold, only a moderator, owner or organization admin creates, changes or deletes a reminder. Making or changing a reminder also needs the right to post in the room (`RoomAuthorizer.CanPostMessage`) and, in a direct room, an allowed direct message. An upsert with a non-empty id that names no item of the room answers `NotFound` and stores nothing, also when the item was deleted a moment before. The board of an archived room takes no write. An edit's reply names the stored author.
3. **Firing.** A Host worker like `AnnouncementWorker`, oldest due first, each in its own transaction. A pass reads the due reminders of an organization in pages by (`due_at`, id) and handles at most a named number (200) of them; one that fails is logged by id, passed over within the pass and tried again on the next, until it is more than an hour late and is marked fired silently. So failing reminders neither stop nor starve the later ones. Under the room row lock (order: room, then item) it claims the item only if it is still unfired and due, so an edit or delete that committed first wins and two Host processes fire once. Then, unless late, closed or archived: append the line, and insert the outbox rows with the line's sequence, reason `ReminderDue = 9` and `due_at` = now, for the members of the decision above (a direct room where the creator may no longer message the other person: the reminder is marked fired and nothing else happens, no line, no push and nothing published, for the creator either (changed by the coordinator, 2026-12-24)) (a pure function in `Nx.Domain`; the lateness is a named constant there). Publish the line to every connection after the commit. Logs hold ids only.
4. **Push.** Reason 9 gets the fixed texts "Đã đến giờ một lời nhắc" and "A reminder is due". Same data keys as a chat push.
5. **In-app notice.** The client keeps that a row is a due reminder. A live one raises the usual candidate, also for the creator: not for a muted room or level "none", unless the reminder is the member's own. The toast has a fixed text of its own and the room title, never the reminder's. The usual "room on screen and seen" and locked rules stay. A line that arrives by sync raises nothing, and neither does one of a room the list does not have yet. The line reads "Đã đến giờ một lời nhắc, xem trong Bảng tin" (and English). If 561 is merged, its desktop notification uses the fixed reminder text.
6. **Choosing the time.** The quick dialog (reminder only) and the board form (when "reminder" is ticked) have a date and a time field in the device's time zone (`TimeProvider.LocalTimeZone`), preset to the first full hour at least 30 minutes ahead. A past choice says so and sends nothing, and so does a local time that does not exist in the zone (a daylight-saving gap; no exception). An edit that leaves both fields alone sends the stored instant unchanged, seconds included. Both require a title. The quick dialog's room message also carries the date and time.
7. **Board.** A reminder row shows its local date and time, and that it has passed. Reminders can be edited (title, content, time) through the same form; delete stays. Leaving the room or finishing the save ends the edit, so the next save creates. Opening the board pane reads it again, and so does a due line arriving for the room on screen.
8. **Words.** D13 in `AGENTS.md` gains "reminders that notify the room at their time and polls, both in internal rooms only (amended 2026-12-24)". In the chat-rules skill, correct the sentence that a system message raises no notification (`reminder.due` does) and add: a due reminder is marked fired, written to the timeline and queued for push in one transaction. Add who is alerted to `docs/deploy/push-providers.md` (Vietnamese). The Showcase follows the new rules.
9. **Two tests 556 left out** (review of PR 732), in `CustomerPushIntegrationTests`; no production change is expected. An assignment that adds a disabled and an erased member beside an active one queues one row, for the active one. With a pending customer-message row for A, B is added to the assignees and the customer writes: B gets a row and A no second one.

## Definition of done

Store tests are `Category=Integration`, seed two organizations and assert exact ids.

- [ ] A due reminder of organization A gets `fired_at`, one System line `reminder.due` and one reason 9 row per expected member with that line's sequence; B's reminder that is not due has none, and no row of B is written by A's pass.
- [ ] In one room: a muted member and a level "none" member get no row, a "mentions" member and a muted creator do, a removed member does not.
- [ ] A second pass, and two passes running together, add no line and no row.
- [ ] With a test trigger refusing outbox inserts, `fired_at` stays null and there is no line; after removing it, the next pass fires once.
- [ ] 61 minutes late, a closed room and an archived room: `fired_at` set, no line, no row; 59 minutes late fires.
- [ ] A deleted reminder and one moved to tomorrow do not fire; a fired one moved to tomorrow fires again then.
- [ ] A direct room where messages are no longer allowed: the due reminder is marked fired and gives no line and no row (changed by the coordinator, 2026-12-24).
- [ ] The path works as the `nx_runtime` login.
- [ ] Service tests: past due time `Invalid`, unchanged past time on edit `Ok`, note with a due time stores none, large-room member `Forbidden` and moderator `Ok`, archived room `Forbidden`, a member who may not post `Forbidden`, a direct message that is not allowed `Forbidden`, an unknown or just deleted id `NotFound` with nothing stored, edit reply names the original author.
- [ ] A Host test with `FakeTimeProvider`: nothing before the time, the event published once after it; one failing organization does not stop the next, and a reminder that always fails does not keep a later one of the same organization from firing.
- [ ] `Nx.FCM.Tests`: reason 9 has exactly the chat keys and the fixed texts in both locales.
- [ ] `Nx.UI.Tests`: a live due line notifies another member and the creator, not a member who muted the room; a synced one does not; other system lines stay silent; the toast holds no reminder title.
- [ ] `Nx.UI.Tests`: the preset time in a non-UTC zone, the UTC instant sent, the past refusal, edit sends the item's id and an untouched time unchanged, leaving the room ends the edit, the row shows the time, opening the pane reloads.
- [ ] The first test of task 9 fails without the member filter of `CustomerPushSql.ListAssignmentRecipients`, the second without `o.member_id = m.id` in `ListMessageRecipients`.
- [ ] A headless test shows the date and time fields only for a reminder, in both places.
- [ ] Each new test fails when its change is reverted.
- [ ] The wire golden files do not change.
- [ ] The PR says which tests ran only in CI and that no phone, desktop window or real provider was tried.

## Constraints

- D5, D9, D13, D17. No packet, field or opcode. No new permission or audit action.
- The likely wrong result is a timer in the client, outbox rows written when the reminder is made, or queueing after the commit.
- The line and the push carry no title or content, and no log does.
- No organization-spanning statement: list organizations, then one tenant session each.
- `BaselineSchemaMigrationTests`, `SqlMigrationRunnerHistoryIntegrationTests` and `Snapshots/schema-catalog.txt` are pinned to the set; without Docker take the snapshot text from the failing CI job.
- Customer conversations keep having no reminder (557).

## Verification

`Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.FCM.Tests`, `Nx.UI.Tests`, then `Nx.Architecture.Tests`, as `AGENTS.md` says.

## Out of scope

Repeating reminders; snooze; per-person reminders; reminders on a message; do-not-disturb; a push for a newly made or changed reminder; live board updates for other members; export, erasure and retention of board items (a gap older than this prompt); polls.
