# 518 — Merging contacts and tagging conversations cannot block each other

> **Type:** fix
> **Scope:** omnichannel
> **Depends on:** nothing open
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Omnichannel/**`
> - `server/Nx.Abstractions/Omnichannel/**`, `server/Nx.Application/Omnichannel/**`
> - `app/Nx.Shell/Services/Omnichannel/**`
> - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/**`, `ui/Nx.UI.Core/Resources/**`
> - `tests/server/**`, `tests/app/Nx.UI.Tests/**`
> - `.agents/skills/omnichannel/SKILL.md`, `.agents/skills/postgres-and-tenancy/SKILL.md` (only a rule that becomes wrong or is missing)

Read the `omnichannel`, `postgres-and-tenancy`, `csharp-conventions`, `avalonia-client` and `testing` skills first.

## Findings

1. `TagSql.LockConversations` locks the conversations of a tag write in id order. `InboxQuerySql.MoveSourcesToSurvivor` updates all conversations of the merged contacts with a plain `UPDATE`, which locks them in whatever order the plan reads them. A merge and a bulk tag over the same conversations can therefore deadlock; PostgreSQL ends one of them with `40P01`.
2. The merge locks contacts first and conversations second. Other writers (`InboundMessageSql`, `RoutingSql`, `ConversationSql`, `MessageAppendSql`, erasure in `DataSubjectSql`) lock a conversation and may then touch its contact, also through a foreign key check. Whether one of them runs against the merge's order has not been checked.
3. `SetConversationTagsAsync` and `BulkTagAsync` insert whatever tag ids they were given (`InsertConversationTags`, `BulkInsert`). That a tag is archived is known from an earlier read, so a tag archived in between is still attached. Since prompt 512 an archived tag that a conversation already has is kept on purpose.
4. `TagSessionService.SetOmnichannelRoomLabelsAsync` puts exactly the ids it sent into the room (`ApplyTags(roomId, _ => distinct)`). Archived tags that the server kept are missing in the client's copy until the next sync.
5. A conversation that has reached its tag limit is refused with the general "invalid" message.

## Tasks

1. The merge locks the conversations it will move in id order before it updates them. A conversation that comes to a source contact in between must not be left behind on the merged contact.
2. Go through the writers of finding 2 and write their lock order down in the PR (table: writer, first lock, second lock). Fix each order that can deadlock with the merge or with a tag write; do not hide one behind a retry. If all are safe, say why, per writer.
3. The inserts attach only tags that are not archived at that moment, decided in the statement, as the delete already does. What the caller is told must match what was stored. A tag that is already on the conversation and archived stays.
4. The client's copy after a tag change equals the server's, including kept archived tags, without waiting for a sync. Use what the server already sends if it is enough.
5. "This conversation has too many tags" gets its own message, for one conversation and for a bulk change, in both languages, if the reply lets the client tell it apart from other refusals. If it does not, leave it out and say so; no packet changes here.

## Constraints

- No migration and no wire change.
- Every statement stays bound to the organization.
- No name, phone number or message text in logs, audit details or exceptions.
- Prompt 514 (audit rows for tag changes) edits `UpsertAsync` and `SetArchivedAsync` of `PostgresTagStore` at the same time. Do not touch those two; merge `master` when asked.
- A concurrency test proves the order with two real transactions and a controlled sequence, never with sleeps or by running a race many times.

## Definition of done

- [ ] PostgreSQL tests: merge against bulk tag over the same conversations in the order that deadlocks today (red without the fix), and one for each further order fixed in task 2
- [ ] PostgreSQL tests: a tag archived between the caller's read and the insert is not attached, for one conversation and in bulk; a kept archived tag stays; a second organization is not touched
- [ ] Client tests: the room's tags after a change with a kept archived tag; the message of task 5, if done
- [ ] The PR has the lock order table
- [ ] Every command below exits `0`

## Verification

Build every project you changed and `app/Nx.Desktop`; build and test `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`. PostgreSQL tests need a database; say in the PR which ones ran only in CI.

## Out of scope

- Restoring archived tags from the app, new tag features, the admin portal.
