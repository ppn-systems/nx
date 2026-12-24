# 566 — A poll in an internal room is a real poll

> **Type:** feat (chat)
> **Scope:** poll storage, its packets, coalesced live counts, the poll card and dialog in the app
> **Depends on:** 565 (merged; it wrote the D13 text for this feature, do not edit `AGENTS.md`). Prompt 561 (PR 735, desktop notifications) runs at the same time and touches the resx files, `LocalizationService.Strings.cs` and `WorkspaceViewModel.Alerts.cs`; 567 touches `deploy/` only. Keep edits in shared files additive.
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/ChatOpCode.cs`
> - `contracts/Nx.Contracts.Chat/Polls/` (new)
> - `contracts/Nx.Contracts.Chat/Messages/`
> - `server/Nx.Abstractions/Chat/`
> - `server/Nx.Abstractions/Persistence/Chat/`
> - `server/Nx.Abstractions/Persistence/DataSubjects/`
> - `server/Nx.Abstractions/Realtime/`
> - `server/Nx.Domain/Chat/`
> - `server/Nx.Application/Chat/`
> - `server/Nx.Application/Identity/DataSubjectExportBuilder.cs` (and the export document types beside it)
> - `server/Nx.Application/Internal/`
> - `server/Nx.Infrastructure/Migrations/Scripts/0049_poll.sql`
> - `server/Nx.Infrastructure/Persistence/Chat/`
> - `server/Nx.Infrastructure/Persistence/DataSubjects/`
> - `server/Nx.Infrastructure/Persistence/Retention/RetentionSql.cs`
> - `server/Nx.Handlers/Chat/`
> - `server/Nx.Handlers/Internal/`
> - `server/Nx.Handlers/Realtime/`
> - `server/Nx.Host/Composition/`
> - `socket/Nx.Socket/`
> - `app/Nx.Shell/Services/`
> - `ui/Nx.UI.Core/Abstractions/`
> - `ui/Nx.UI.Core/Models/`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.Storage/`
> - `ui/Nx.UI.Showcase/`
> - `ui/Nx.UI.ViewModels/Workspace/`
> - `ui/Nx.UI.Components/Views/Composer/`
> - `ui/Nx.UI.Components/Views/Timeline/`
> - `ui/Nx.UI.Components/Views/Workspace/`
> - `ui/Nx.UI.Components/Views/WorkspaceView.axaml`
> - `tests/contracts/Nx.Contracts.Tests/`
> - `tests/server/Nx.Server.TestDoubles/`
> - `tests/server/Nx.Application.Tests/`
> - `tests/server/Nx.Host.Tests/`
> - `tests/socket/Nx.Socket.Tests/`
> - `tests/app/Nx.UI.Tests/`
> - `.agents/skills/chat-rules/SKILL.md`
> - `docs/pdp-compliance.md`
> - `docs/execution/566-real-polls.md`

## Findings (line numbers of master 12c0eef2; master is now ca7dfc34, so find the names again)

1. Today's poll is text. `CreatePollModalViewModel.ConfirmCreateAsync` (`CreatePollModalViewModel.cs:114-143`, at most 8 options, line 20) builds numbered lines behind `PollMessagePrefix` and sends an ordinary message. No packet, table or vote exists.
2. Much comes free if the poll is a `MessageKind.User` message whose body is the question: order, idempotency, unread, preview, push, search, pin, quote, reaction, recall, expiry, history floor. Another kind would drop out of every `kind = {MessageKindUser}` filter (`RoomTimelineSql.cs:44,145`, `MessageSearchSql.cs:25,54`, `MessagePinSql.cs:19`, `RoomMessageAppendSql.cs:36`) without a compile error.
3. A client replaces its row with a pushed snapshot. Writes build that snapshot with `ChangedMessageReader.AddCommands` (reaction, pin and edit stores; recall returns a tombstone), pages with `MessagePageHydrator` (`:22` one room, `:95` search and oversee). A poll missing from either is stripped from the row by the next reaction or pin.
4. A reaction takes a room sequence, bumps `mod_seq` and pushes the whole message (`PostgresMessageReactionStore.cs`, `RoomReactionService.cs`). Done per vote, one poll in a large group floods the room lock and every member's sync.
5. Sync returns only rows above the `mod_seq` cursor (`RoomTimelineSql.SyncRoomDelta`, `:159`). State that changes without `mod_seq` needs its own read.
6. Retention tombstones message rows, it does not delete them (`RetentionSql.cs:35,84`), so a cascade from `message` never runs; reactions have explicit deletes there, in recall (`PostgresMessageMutationStore.cs:179`) and in erasure (`PostgresDataSubjectErasureStore.cs:92`). The export has no reactions (`DataSubjectSql.Export.cs`).
7. `MessageMutationPolicy.DecideEdit` (`MessageMutationPolicy.cs:48-50`) refuses a message with a file; nothing would refuse one with a poll, and editing a question after votes changes what people voted for.
8. The chat band uses `0x2000`-`0x20AA` for requests and `0x2800`-`0x2805` for events (`ChatOpCode.cs`). At authoring time `0x20B2`-`0x20BD` occur in no `contracts/`, `tests/contracts/` or `server/` file here or on any remote branch.

## Decided

- **A poll is a user message plus a `poll` row.** The body is the question. No new `MessageKind`.
- **Names or anonymous is chosen at creation and never changes; names are the default.** A class or a shift list needs to know who; feedback about a teacher or a manager needs that nobody sees who, and the voter must know which before voting. Anonymous means no member and no administrator can get voter ids or choices through Nx, a data export included; the database still holds them, which is what makes one member one vote. The text in the app says "others cannot see who voted", not more.
- **A vote moves no sequence, stamps no `mod_seq` and sends no push notification.** The poll has its own `version`.
- **No worker for the end time.** A poll is closed when it was closed or its end time has passed, by the server's clock.
- **Voting follows membership, not the posting policy:** members of an announcement-only group vote. Creating follows the rules of a send.
- A closed or archived room, and a closed poll, refuse every change of a vote, withdrawal included: the result is final.

## Tasks

1. **Migration 0049.** `poll` (organization, room, message, options `text[]`, multiple, anonymous, `closes_at`, `closed_at`, `closed_by`, `version`), keyed like `message_reaction` with a cascading foreign key to `message`. `poll_vote` (organization, message, member, `option_mask`), primary key organization, message, member, with a cascading foreign key to `poll` and an index by organization and member. Forced RLS and grants on both. Update the four pinned test files the `postgres-and-tenancy` skill lists (two new policies).
2. **Wire.** New in `Polls/`:

   | Opcode | Packet |
   |:--|:--|
   | `0x20B2`/`0x20B3` | `CreatePoll` (room, client message id, question, options, multiple, anonymous, end time or 0) / reply with status and the message |
   | `0x20B4`/`0x20B5` | `VotePoll` (room, message, option mask; 0 withdraws) / reply with status and the poll |
   | `0x20B6` | `ClosePoll` (mutation) |
   | `0x20B8`/`0x20B9` | `GetPolls` (room, at most 50 message ids) / reply |
   | `0x20BA`/`0x20BB` | `ListPollVoters` (room, message, option, after member id, limit at most 50) / reply with id, name, erased flag, has-more |
   | `0x20BC` | `PollChangedEvent` (room, message, poll) |

   The poll shape carries options, per-option counts, voter count, multiple, anonymous, end time, closed time, version, and the viewer's mask with a flag "mask present". It never carries another member's id. `MessageWire` gains it as an array of zero or one (wire members are never null). `0x20BC` is an event below `0x2800`; say so in its comment.
3. **Create.** Question trimmed, 1 to 300 characters. 2 to 10 options, each trimmed, 1 to 120 characters, no two equal ignoring case. End time 0 or in the future and at most 365 days ahead. Same permission and checks as a send, no mentions, no reply, no file. The poll row is written in the append transaction; a retry with the same client message id returns the first message, with its poll, and writes nothing. The push of the new message goes to every connection, the creator's included.
4. **Vote.** One transaction that locks the `poll` row only (not the room row) and then checks, in later statements so that they see what committed during the wait: membership, message visible to the caller (not cleared, hidden, expired, recalled), room neither closed nor archived, poll open, mask within the options, at most one bit for single choice. It replaces the caller's row (or deletes it for 0) and raises `version`. The same mask again is `Ok` and changes nothing. Counts and `version` are always read by one statement, or under the lock. Closed poll or room is `Conflict`. Recall deletes the `poll` row, so a vote waiting on it finds none.
5. **Close.** The author of the message, a moderator or owner of the group, or an organization administrator who is a member (decide in `RoomAuthorizer`); in a direct chat only the author. Not in a closed room. Closing raises the poll's `version` (so a count event read before it cannot reopen the card), takes one room sequence, stamps the message's `mod_seq` and pushes the message with a new `RoomTimelineEventKind`, so offline members learn it from sync. Closing a closed or ended poll is a no-op with no sequence.
6. **Live counts.** After a committed vote the server marks that poll; at most once per 2 seconds per poll it reads the counts once and multicasts `PollChangedEvent` to the room group, without a mask, leaving out members who may not see the message (`MessageHydrationSql.ListMembersWhoMayNotSeeMessage`, as a changed-message push does): the event carries the option texts. Take the mark off before reading, so a vote during the read schedules another. Use the injected `TimeProvider`. No timer exists for a poll nobody votes on. The voter gets the fresh state in the reply; the voter's other connections get one event with the mask at once (signed-out connections are left out, as for other member pushes). One organization lives on one node (D8), so the mark is in memory; an event lost in a restart is repaired by task 8.
7. **Reads.** Page hydration (history, newest, sync, search, oversee) and `ChangedMessageReader` attach polls, with one statement for all polls of a page, not one each. A push carries no mask; a page carries the viewer's. `GetPolls` and `ListPollVoters` apply membership, organization and the visibility filters in SQL; ids that do not pass are left out. `ListPollVoters` answers `Forbidden` for an anonymous poll to everyone, the author and administrators included. An overseer sees counts, cannot vote and cannot list voters. A late joiner who can see the message can vote; a member who left keeps the vote counted.
8. **Client.** Socket client, a poll session interface, Shell service, Showcase fake. The card shows question, options with counts and share of voters, the own choice, "anonymous", end time, closed state, "who voted" (not when anonymous) and "close" (only for who may). A snapshot without a mask keeps the held one; an older `version` is ignored and an equal one is applied (the event with the mask and the room event share a version, and erasure changes counts without raising it); an event for a message not held is dropped. After every reconnect and when a room is shown, ask `GetPolls` for the newest 50 held poll rows. The poll is stored in the local message payload (no new schema step) without advancing the sync cursor or losing the row's expiry. Offline and in oversee mode it shows the last counts and cannot be changed.
9. **Dialog.** The create dialog sends `CreatePoll` with the multiple, anonymous and end-time choices, keeps one client message id across retries, and stays open with a message when refused or unanswered. Nothing is queued for later. No entry in a customer conversation.
10. **Edit, forward, quote.** Editing a poll message is refused by the server (`NotEditable`) and not offered. Forwarding is not offered for a poll, and `MessageForwarder` refuses one too. Quote, pin, reaction, recall, search and copy work on the question as on any message.
11. **Privacy and retention.** Recall and both retention tombstones delete the `poll` row (votes cascade); legal hold skips them as it does the message. Erasure deletes the member's votes in batches like reactions; the options they wrote stay with the message. The export gets the member's votes on named polls (room, message, chosen option texts, time) and the options of polls they created. For an anonymous poll it lists room and message only, no choice and no time: an export is downloaded by the administrator who asked for it, not by the member (`DataSubjectService.GetExportDownloadAsync`). Update `docs/pdp-compliance.md`.
12. Remove the text-poll code and `PollMessagePrefix`. Replace, do not weaken, the tests that assert the text body (`MessageActionsAndMentionTests`, `DialogConversationTests`, `PostingRestrictionTests`, `QuickReplyExpansionTests`): the dialog still targets the room it was opened in and still respects the posting rules. Add the poll rules to the `chat-rules` skill, with the exception to "every timeline change takes one sequence value".

## Definition of done

- [ ] Golden files, `ExpectedBoundedFieldCount` and `PacketRoundTripTests` cover the new packets, shape and enum value.
- [ ] PostgreSQL tests (`Category=Integration`) with two organizations: A cannot read, vote on, close or list voters of B's poll by id (`NotFound`, B's counts unchanged); an isolation case runs as `nx_runtime`.
- [ ] A PostgreSQL concurrency test: one member sending different single choices from parallel calls ends with one row and one bit; 50 members voting at once give a voter count of 50; no vote is accepted after a concurrent close or recall commits.
- [ ] A test shows that a vote leaves `room.last_seq`, `message.mod_seq` and `notification_outbox` unchanged, and that closing takes exactly one sequence that sync then returns.
- [ ] Service tests: each limit of task 3; a retried create gives one message and one poll; vote, change, withdraw; same vote twice keeps `version`; two bits on single choice is `Invalid`; ended by time, closed, and closed room are `Conflict`; a non-member gets the status of a reaction; who may close, as a table; edit of a poll is refused.
- [ ] A host test with an anonymous poll collects every packet received by the author, an administrator and an overseer (create, push, sync, history, search, `GetPolls`, event, voter list) and finds no voter id of another member; `ListPollVoters` is `Forbidden` for all.
- [ ] A host test with a fake `TimeProvider`: 100 votes inside one interval give one room event with the final counts and one count read; a vote cast during the read gives a second event.
- [ ] Tests: a reaction and a pin on a poll message keep the poll; recall, both tombstones, and erasure leave no row of task 11 (and keep them under legal hold); the export lists the votes, and no choice of an anonymous one.
- [ ] A test shows that a member who joined without the earlier history, or deleted the poll message for themselves, gets no `PollChangedEvent` for it.
- [ ] View-model tests: late event with an older version; push without mask keeps the choice; reconnect asks `GetPolls`; offline and oversee cannot vote; a refused vote restores the shown choice; no forward, no edit; a customer conversation offers no poll. A headless test votes from the card.
- [ ] Log tests: a vote logs no option and no member id together with a poll.
- [ ] Each new test fails when its change is reverted.

## Constraints

- D5 no version bump, D9, D17: no question or option text in logs, push or audit.
- Do not send a vote through `message_reaction`, a new message, or `RoomTimelineEvent` per vote.
- Do not put voter ids in `PollWire` for named polls either; they leave only through `ListPollVoters`, so the anonymous rule has one place.
- Do not keep a count column that erasure or a retry can make disagree with `poll_vote`.

## Verification

`Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.UI.Tests`, then `Nx.Architecture.Tests`, as `AGENTS.md` says. The screens cannot be looked at in a cloud session, and the PR says so.

## Out of scope

Polls in customer conversations; editing a poll or adding options; options added by voters; ranking; hiding counts until the end; a reminder to vote; searching option texts; an organization setting about anonymity; a portal screen.
