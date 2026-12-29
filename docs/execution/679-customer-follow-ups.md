# 679 — A follow-up reminds the agent about a customer (server, wire, socket client)

- **Type:** feature, second part of sales care (owner decision D14, amended 2026-12-29; skill `omnichannel`, section "Sales care")
- **Scope:** one next task per customer, its reminder at the time, its packets and the socket client. No screen.
- **Depends on:** nothing; do not wait for 678 (deals) and do not refer to its tables. Both change the goldens, `ConversationWire`, composition, merge and data-subject code: expect one merge. 677 changes the goldens too.
- **Declared paths:** as 678, with `FollowUps/` in place of `Deals/`, migration `0056_follow_ups.sql`, and in addition `server/Nx.Domain/Chat/NotificationReason.cs`, `server/Nx.Host/Reminders/` or a new `server/Nx.Host/Omnichannel/` worker, `server/Nx.Host/Composition/HostWorkers.cs`, `satellites/Nx.FCM/` (text of the new reason only), and the push text files of the clients that switch on the reason. In full: `contracts/Nx.Contracts.Omnichannel/`, `server/Nx.{Domain,Abstractions,Application,Handlers,Host,Infrastructure}/`, `socket/Nx.Socket/`, `satellites/Nx.FCM/` and their tests, only for this feature.

## Findings

- `ReminderWorker` and `RoomBoardSql` fire the reminders of rooms: due rows oldest first, `fired_at` written in the transaction that makes the result, bounded passes, failures do not hold back others. Follow that pattern; do not widen the room code.
- `CustomerPushSessionQueries` queues a push about a customer conversation in the transaction of its cause and leaves out a member who may not read it.

## Decided

1. **`FollowUp`** belongs to a contact and names the conversation it was made in: kind (`FollowUpKind : byte`: Message 1, Call 2, Meet 3, Other 4), note (at most 200 characters), due time, the member it is for, who made it, version, `fired_at`, done time and who, or cancelled. A partial unique index allows one open follow-up per contact; setting a new one replaces the open one (cancelled, kept).
2. It is for the member who sets it unless they name another member who may handle customers. Due time: from now to two years ahead; a client sends an instant, never a word like "tomorrow".
3. **At its time** it fires once: push to its member (new `NotificationReason.FollowUpDue = 10`) and a realtime event to that member's connections. The push says that a follow-up is due; it carries no customer name, phone or note. A member who is disabled or may no longer read the conversation gets nothing, and the follow-up stays open and overdue. Firing never sends anything to the customer and never closes the follow-up. After a longer stop of the server, what is overdue fires once.
4. **Done** can carry the next follow-up in the same request, so that a customer does not fall out of care between two calls.
5. **Permission and visibility:** read = `omnichannel.conversation.read`, write = `omnichannel.conversation.handle`, each with the visibility rule of `GetContact`. A colleague who can see the customer may finish or move the follow-up.
6. **Packets**, one per verb: get the open follow-up and at most 20 finished ones of a contact, set, finish, cancel. Opcodes from 0x40B0; events `FollowUpChangedEvent`, `FollowUpDueEvent` from 0x4818. (678 uses 0x40A0 and 0x4810.) The changed event goes to the audience of `ContactChangedEvent`, after the commit.
7. `ConversationWire` gets the due time of the contact's open follow-up (0 = none), without a query per row; show the plan in the PR.
8. **Merge:** follow-ups move to the survivor; with an open one on both sides the earlier one stays open, the other is cancelled. **Erasure of the contact** blanks the note and cancels the open one. The contact export carries them. Erasure of a member treats them like the other rows a member made. No note, name or phone in logs, push or audit payloads. No audit row: the rows are the record.
9. A follow-up of a group conversation is refused.

## Definition of done

- Two-organization isolation for every statement, and the visibility rule with an agent who sees only assigned conversations.
- Tests: fires once with two passes at the same time; a failing one does not hold back others; finish against fire, replace against fire, merge against fire and erasure against fire on PostgreSQL; finish with a next one is one transaction.
- A test that the push payload of the new reason holds ids and the reason only, on every platform the satellite serves.
- Goldens, parity, bounds, doubles and socket client with tests as in the skills `wire-and-handlers` and `postgres-and-tenancy`.

## Verification

Contracts, Socket, Application, Host, FCM and Architecture tests; integration tests on a local PostgreSQL if Docker is missing, and say so.
