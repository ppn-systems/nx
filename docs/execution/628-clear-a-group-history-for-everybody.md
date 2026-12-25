# Prompt 628: an administrator can clear a group's history for everybody

- Type: `feat`
- Scope: `chat`
- Depends on: 627 (the confirmation dialog) for the client part. Start with the server part; merge `origin/master` when the orchestrator says 627 has landed, then do the client part.
- Owner request 2026-12-25: when clearing a history, choose "only me" or, for an administrator, everybody.

**Declared paths**

```
contracts/Nx.Contracts.Chat/, contracts/Nx.Contracts.Identity/Audit/AuditAction.cs
server/Nx.Domain/Chat/, server/Nx.Application/Chat/, server/Nx.Application/Retention/, server/Nx.Abstractions/
server/Nx.Infrastructure/Persistence/Chat/, server/Nx.Infrastructure/Persistence/Retention/
server/Nx.Handlers/Chat/
server/Nx.Application/Storage/StorageService.cs   (added by the decision on #806: the download check)
socket/Nx.Socket/
app/Nx.Shell/Services/
ui/Nx.UI.Core/, ui/Nx.UI.ViewModels/Workspace/, ui/Nx.UI.Components/Views/, ui/Nx.UI.Showcase/
wasm/                             (only the words of the two audit actions and their list)
server/Nx.Infrastructure/Migrations/Scripts/0053_room_cleared_for_all.sql
tests/                            (including the golden files)
.agents/skills/chat-rules/SKILL.md
docs/execution/628-clear-a-group-history-for-everybody.md
```

## Findings

1. A clear is one number per member: `room_member.cleared_before_seq`. Every reader (timeline, sync, search, pins, polls, reactions, unread and mention counts) already leaves out what lies at or below it, and the other devices of a member learn of it through `RoomListChangeKind.HistoryHidden`.
2. `room.history_floor_seq` keeps later members from reading what lies below it; every insert of a `room_member` row takes it.
3. The retention purge erases the text and the files of what every member has cleared (`ListClearedHistoryRooms`, `TombstoneClearedMessages`), and leaves rooms and organizations under legal hold alone. It skips rooms with `allow_new_member_history = true`, because a new member could still read there; at or below the history floor that is not so.
4. `RoomModerationService.DeleteRoomAsync` writes no audit entry.

## Decided

- New packet `ClearRoomHistoryForEveryone` (`0x20AE`; room id and the sequence the caller saw), answered like the other room mutations. The existing packet stays for "only me".
- Allowed, in a group or channel, to the owner of the room and to an organization administrator or owner; in a direct chat to either of its two current members, whatever their role in the organization, and to nobody else (an organization administrator who is not one of the two never). By a rule of its own in `RoomAuthorizer`, checked again under the room's row lock. Never in a closed or deleted room. A unit's room is allowed for organization administrators. A sequence above `last_seq` is `Invalid`. (Owner decision 2026-12-25 for the direct chat.)
- A clear for both of a direct chat needs no right to post, like a recall: it works when the other person blocked the caller, switched off stranger messages or is locked. Opening the direct chat again never lowers the floor or brings anything back.
- In one transaction, in the lock order of `postgres-and-tenancy` (room, then members in id order): raise `history_floor_seq`, `room.cleared_for_all_seq` and every member's `cleared_before_seq` to the given sequence, never lowering either, recount mentions as the single clear does, write a system message that says who cleared the history (`history.cleared`, a new `RoomSystemEventCodes` value) and the audit entry.
- After the commit every connection of every member in the room learns of it through the existing `HistoryHidden` path; the client that asked is treated as today. No push notification.
- The purge erases such a range at its next run also when `allow_new_member_history` is true. It reads the position of the clear (`room.cleared_for_all_seq`), not the floor: adding a member or appointing an owner raises the floor and must erase nothing (decision 2026-12-25, after review). Legal hold keeps the content as today; the members no longer see it either way.
- An overseer (`compliance.oversee.read`) sees the messages until the purge erased them. Do not change this.
- Notes, reminders and other board items stay: they are not history. A poll disappears with its message.
- Audit: `RoomHistoryClearedForEveryone = 75` and `RoomDeleted = 76` (dissolving, in the same transaction as the archive), ids only.
- Client: in the dialog of 627 the clear case offers "Chỉ mình tôi" (chosen at first) and "Tất cả mọi người trong nhóm", the second only to those the rule allows. With the second the text says that everybody loses the messages and files up to now and that it cannot be undone, and the tick of the dissolve case is needed. In a direct chat the second choice reads "Cả hai bên" / "For both of us", needs the tick, and its text names the other person and says that they lose the messages and files too and that it cannot be undone. A direct chat with oneself, if there is one, offers only "Chỉ mình tôi".
- Client, found while fixing PR 803: `HiddenHistoryPushService.ApplyAsync` (`app/Nx.Shell/Services/`) writes the room row without a `try`, so when the local store cannot write (a full disk) that pass dies and later `HistoryHidden` pushes of the session are not handled. Fix it in the client part: a failed local write stops neither the removal from the screen nor any later push, and what the store could not remove stays hidden in this session. Build on `UnstoredMessages` and the kept answers that PR 803 adds to `RoomSyncSessionService` / `OmnichannelRoomSessionService`; no second mechanism.
- Files: a member must not be able to reach a file of a cleared message through the shared media list or a new download link. Check both paths; if one ignores `cleared_before_seq` today, fix it for both kinds of clear, or stop and say so when it needs a migration.
- Migration `0053_room_cleared_for_all.sql` (approved 2026-12-25, after review), with the test files pinned to the migration set: `BaselineSchemaMigrationTests`, `SqlMigrationRunnerHistoryIntegrationTests`, `Snapshots/schema-catalog.txt`, `OrganizationRenameMigrationIntegrationTests`.

## Definition of done

- [ ] Rule tests for every role and room kind, and the two-organization case.
- [ ] Direct chat: both people, a third member, an organization administrator outside the chat, another organization, the blocked and the locked peer, the peer offline and back at the next sync; opening the chat again brings nothing back.
- [ ] Store tests against PostgreSQL: all members raised and none lowered; a member who joins, is added or accepts an invitation later reads nothing below; a message that commits during the clear with a higher sequence stays; unread and mention counts; closed and deleted rooms; two clears at once; a clear against a send and against a recall do not deadlock.
- [ ] Purge tests: erased with `allow_new_member_history` true up to the position of the clear, kept above it, nothing erased for a floor raised by adding a member, kept under legal hold of the room and of the organization, files queued for deletion.
- [ ] A test over a real connection: another member who has the room open loses the messages without reloading, and one who was offline loses them at the next sync, including the local store.
- [ ] Client tests: who sees the second choice, "only me" sends the old packet, the choice is reset each time the dialog opens, refusal shown in the dialog; the words of the direct chat.
- [ ] A local write that fails once and always while a history is hidden, followed by a second push for the same and for another room.
- [ ] Both audit actions have their words in the portal in both languages. The golden files are updated.
- [ ] `chat-rules` says in at most four lines what a clear for everybody is.

## Constraints

Read `wire-and-handlers`, `postgres-and-tenancy`, `chat-rules`, `identity-and-privacy`, `avalonia-client`, `admin-portal` and `testing`. No message text, room name or member name in logs or audit payloads. Integration tests need PostgreSQL: install it by apt when Docker is missing, and say what only CI ran.

## Verification

Build `server/Nx.Host`, `app/Nx.Desktop` and the portal; run the test projects of what was touched and `Nx.Architecture.Tests`.

## Out of scope

Clearing customer conversations, clearing from the admin portal, a schedule, undo.
