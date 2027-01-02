---
name: chat-rules
description: >-
  Invariants of Nx internal chat that code review cannot see from one file:
  per-room sequence and ordering, idempotent send, commit-then-publish, state
  sync and its paging flags, edit and recall, retention tombstones, reactions,
  mentions and @all, read receipts and typing limits, search, oversee reads.
  Use when changing rooms, messages, the timeline, sync, notifications or chat
  SQL on the server or the client. Not for Zalo or Messenger conversations
  (see omnichannel).
---

# Chat rules

Owner decision D13 defines the feature set; D9 and D17 apply throughout. The model is Organization → Member → Room (DM, public channel, private channel) → Message. Replies are inline quote-replies in the room's own timeline; there are no thread rooms.

Where a feature lives: packet and opcode in `contracts/Nx.Contracts.Chat`, policy in `server/Nx.Domain/Chat`, interface in `server/Nx.Abstractions`, service in `server/Nx.Application/Chat`, SQL, store and reader in `server/Nx.Infrastructure/Persistence/Chat`, handler in `server/Nx.Handlers/Chat`, wiring in `server/Nx.Host/Composition`, client in `socket/Nx.Socket`. Read the neighbouring feature before adding one; the skills `wire-and-handlers` and `postgres-and-tenancy` list the files that move together.

## Ordering

- Order is the per-room sequence, allocated in the write transaction under the room row lock. Never order or page by timestamp, never let a client choose a sequence, never use `OFFSET`.
- Every timeline change takes one sequence value and stamps the row's modification sequence: send, edit, recall, reaction change, pin. A mutation that turns out to be a no-op or is denied rolls back, so the stream has no holes. Gap detection on the client depends on that. The one exception is a poll vote (see Polls).
- Message identity is its id, never the sequence alone.

## Membership and invitations

- A write that removes a `room_member` row cancels that member's pending invitation to the room, and one that adds a member settles it as accepted: in the same transaction, under the room row lock, in the order room, invitation, `room_member`. An old invitation must never bring a removed member back.

## Administration and closed rooms

- `archived_at` means the room is gone for every reader. A closed room is `closed_at`: members keep reading, nothing is posted, edited, joined or typed, and it can be reopened. Closing deletes nothing, so a legal hold does not stop it. Recall and removing one's own reaction still work.
- Administration (`RoomAdministrationPolicy`) covers channels only and reads no message, topic or read position. An administrator never adds or appoints themselves into a room, and whoever they add to a private channel reads from then on only, whatever `AllowNewMemberHistory` says. A room with a `ManagedSource` changes only through its unit. Demotion is for owners only.
- History floor (`room.history_floor_seq`): every administrator add to, or owner appointment in, a private channel raises it to `last_seq` in that transaction, and it never falls. Every new `room_member` row, by any path (add, invitation, join, unit sync), takes `cleared_before_seq >= history_floor_seq`, so somebody let in by the administrator cannot hand the earlier history on. A new insert path must do the same.
- A closed room also refuses changes of name, topic, avatar, management settings and sharing, and cannot be deleted until it is reopened. The store re-checks `closed_at` under the lock for add, join, reaction and pin.
- Each change posts a `MessageKind.System` message whose body is a `RoomSystemEventCodes` code, which clients put into words. A system message is never a preview or a search result, counts as no unread and raises no notification (`reminder.due` is the one that does), and cannot be edited, recalled, reacted to, pinned or replied to.

## Sending

- The client creates one client message id per logical message and reuses it on every retry. The server looks it up before taking the lock and, on a unique violation, returns the original reply. A retry never creates a second row.
- Commit, then publish. Events go out after the transaction commits, through the per-room serial dispatcher, and not to the sending connection. Never publish from inside a store. Realtime delivery is best effort; correctness comes from sync. What follows a commit is not cancelled with the request: pass `CancellationToken.None`, as the room services do (omnichannel and identity services use `AfterCommit.PublishAsync`).
- Typing and presence are never stored.

## Sync

- Sync is state-based: the client asks for rows whose modification sequence is above its cursor, per room, after every connect or resume.
- The paging flag means something different in each reply: in the room sync reply it means the result was limited to the newest page and the client replaces what it has; in the conversation sync reply it means more pages follow; in the history reply it means older messages exist. Do not unify them.
- What one member no longer sees (deleted for me, cleared history) is not a row change and moves no modification sequence. The room sync request names the lowest room sequence the client holds; the reply carries the sequence the member cleared up to and the ids they hid from there up, also in a limited result. Past `SyncRoomReply.MaxHiddenMessageIds` it names none and answers as a limited result. The client removes, in the transaction that applies the messages, the named and cleared rows and, for a limited result, the rows it held before the request that are not in the page; a row that arrived later stays.
- A hide or clear that changed something sends `RoomListChangeKind.HistoryHidden` to that member's other connections only. No other member, log or push notification learns of it. A client syncs the room only if it holds any of it; otherwise the next load of the room removes the rows.
- A clear for everybody (`ClearRoomHistoryForEveryone`; in a group its owner or an organization administrator, in a direct chat either of its two members and no one else; never a closed room) raises `history_floor_seq` and every member's `cleared_before_seq` in one transaction, never lowering, then posts `history.cleared` and audits. It also records `room.cleared_for_all_seq`, the only floor the purge may erase up to (a floor raised by adding a member erases nothing), even with `allow_new_member_history`; a legal hold keeps it.
- A member gets no file of a message they cleared, by either clear: forwarding it answers `NotFound`. The overseer still reads it until the purge, and only a clear for everybody takes its file out of the file library.

## Edit, recall, retention

- An edit follows the posting rules of a send (permission, room policy, member permission, the direct-room rule), with the room part checked again under the room lock. Recall does not: a member who may no longer post can still take back their own message.
- Recall erases, it does not delete: the row stays as a tombstone with the body cleared, the pin is removed, the attachment object is marked recalled, mention rows and pending notifications are deleted and mention counts recomputed, all in one transaction. No edit history is kept.
- The author's recall window and the other limits are constants in `ChatDomainPolicy`. A holder of the delete-any permission has no window, cannot remove messages in DMs, and is audited with ids only.
- Retention purge also tombstones; see `identity-and-privacy`.

## Files an administrator can see or remove

- The file library (D12; rights and audit in `identity-and-privacy`) is never sent the text beside a file. A history cleared for all, a recalled and an expired message are not in it.
- A message can lose its file and keep its text (D13). It is not a recall, and the message cannot be edited afterwards.
- `compliance.file.delete` reaches the files of private channels and of 1-1 messages too, which the library never opens (D12). It removes a file, never a message, so the delete-any permission still removes no message in a DM.

## Mentions, receipts, notifications

- Mentions are structured member ids sent with the message, never parsed from the text. `@all` is stored once on the message and never expanded into per-member rows or counts. A mentioned id from another organization fails the send; a member who is not in the room is dropped silently.
- Which mentions count in `room_member.mention_count` is one predicate, `MentionCountSqlColumns.CountedMentions`; a new writer of the count uses it. Unread and `@all` counts in the room list leave out what the member deleted for themselves too.
- A statement that recounts runs after the member's row is locked, as its own statement: a count inside the statement that waits for the row misses a send that commits during the wait.
- Typing indicators and per-member read receipts are sent only below the room-size limits in `ChatReceiptPolicy`, and one organization setting switches both off.
- Notification rows and push payloads carry ids and a numeric reason only (D17).
- A due reminder is marked fired, written to the timeline and queued for push in one transaction (`PostgresRoomBoardStore.FireReminderAsync`).

## Polls

- A poll of Nx is a message with a `poll` row; internal rooms only. A poll of a Zalo group is another thing: an `omni_poll` row that mirrors Zalo (see `omnichannel`). The question is the message body, so quote, pin, reaction, search and copy work as for text. It cannot be edited or forwarded.
- A vote is not a timeline change: it takes no sequence value, moves no `mod_seq` and writes no notification. Counts are computed on read, never stored. Clients learn of votes through `PollChangedEvent`, coalesced per poll, and ask `GetPolls` for the polls they hold after every reconnect and when a room is shown. Closing is a timeline change and takes one sequence value.
- A pushed state carries no viewer mask; the client keeps the one it holds, and ignores a state with an older version.
- No wire type carries voter ids with a poll. `ListPollVoters` is the only way to names, and it refuses an anonymous poll for everyone. An overseer sees counts only, and cannot vote or list voters.
- A new path that removes a message's content must delete its poll, as recall and both retention tombstones do.
- No question, option text or choice goes to a log, push or audit payload.

## Search and oversee

- The access check (membership and organization) is part of the search SQL itself, not a filter afterwards. User text is always a bound parameter. Search is unaccented and Vietnamese-aware (D11); query text is never logged.
- Oversee reads are read-only and audited; the rules are in `identity-and-privacy`. On the client, oversee mode hides the composer and sends no read markers. A message of an overseen room offers only what reads, copies or stays on the device, also one the overseer once wrote there: a new act of a message asks `MessageActionPolicy.IsReadOnly`. The server hands the files of a room to its members, so such a room offers save and open only for a file the device holds (`MessageActionPolicy.OffersFile`).

## Tests to copy

Two-organization isolation tests (`MentionOrganizationIsolationIntegrationTests` and its siblings in `tests/server/Nx.Application.Tests`) and the publish-order characterization test show the expected shape for a new chat feature.
