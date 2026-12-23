# 534 — Delete chat files that no message holds

> **Type:** fix
> **Scope:** storage
> **Depends on:** 533 (index `ix_message_attachment_object`)
> **Declared paths:**
> - `docs/execution/534-unsent-chat-files.md`
> - `server/Nx.Application/Retention/**`, `server/Nx.Abstractions/Persistence/Retention/**`, `server/Nx.Infrastructure/Persistence/Retention/**`
> - `server/Nx.Infrastructure/Migrations/Scripts/0045_unsent_chat_files.sql`
> - `server/Nx.Infrastructure/Persistence/StorageSql.cs`
> - `server/Nx.Infrastructure/Persistence/DataSubjects/**`, only to move the shared quick-reply statement
> - `server/Nx.Infrastructure/Persistence/Omnichannel/**`, only the quick-reply store and the append of an outbound message
> - `server/Nx.Infrastructure/Persistence/Chat/**`, only the append of a message
> - the store interfaces, append results and services of those writes (`server/Nx.Abstractions/**`, `server/Nx.Application/{Chat,Omnichannel}/**`), only as far as task 3 needs
> - `tests/server/**`

## Findings

1. The app uploads a chat file (`ChatAttachment`) when Send is pressed, and sends the message in a second call (`AttachmentSessionService`). If the message is refused, or the app closes in between, the file stays `Committed` for ever. A repeated send uploads the file again and leaves another one behind.
2. A file of a quick reply is a `ChatAttachment` without a room. `PostgresQuickReplyStore` drops the reference when the reply is deleted or its files change, and the file stays. The erasure of a member already queues such files (`DataSubjectSql.QueueUnreferencedQuickReplyAttachments`).
3. These files count towards the organization's storage limit and nobody can see or remove them. They hold personal data.
4. #694 solved the same for profile pictures: `RetentionSql.LockUnusedProfilePictures` and `QueueUnusedProfilePictures`, two statements in one transaction. Follow its shape. The delete queue behind it keeps shared blobs and respects legal hold.
5. Checking that a file is usable and storing its id are two transactions for a chat message (`MessageAttachmentResolver`, then the append), an outbound message (`ResolveOutboundAttachmentAsync`, then the append) and a quick reply. With a cleaner running, a message could end up holding a deleted file.

## Tasks

1. **Sweep.** A new step beside the one for profile pictures queues objects that are `ChatAttachment` and `Committed`, were committed between 30 days and 24 hours ago, and are held by no `message`, no `omni_message` and no `omni_quick_reply.attachment_object_ids`. Both bounds are named constants. The older bound keeps the hourly work proportional to recent uploads: a file in use is not checked for ever.
   - Batches, batch cap, organization and room legal hold as in the step for profile pictures. The limit counts unheld files, not candidates.
   - Quick replies are few per organization and their ids sit in an array: read them once, not once per file.
2. **Quick replies.** Deleting a quick reply, or saving it with fewer files, queues the dropped files in the same transaction unless something else holds them. Reuse the existing statement; move it to a shared place instead of copying it.
3. **Attaching.** The transaction that stores a file id in a chat message, an outbound message or a quick reply locks the object (`FOR SHARE`, `Committed`). If it is gone nothing is stored and the caller gets the status it gets today for an unusable file. A repeated send that was already stored keeps answering as today. A message without a file runs no additional statement and no additional round trip.
4. **Migration `0045`:** a partial index for the sweep on committed chat files by `committed_at`, if the plan needs it. Update the tests pinned to the migration set.

## Definition of done

- PostgreSQL tests: an unsent file is queued after 24 hours and not before, and not when older than the window; a file held by a chat message, by an outbound message or by a quick reply is never queued; a forwarded copy and its source are independent; a recalled file keeps its own path; legal hold of the organization and of the room; a second organization is untouched; more held files than one batch do not hide an unheld one.
- Quick replies: delete, replace one file of two, and a file also held by a sent message or by another reply.
- A race test in both orders for each of the three writers. Each fails when the lock of task 3 or the second test of the sweep is removed.
- `EXPLAIN (ANALYZE, BUFFERS)` of the sweep in the PR, for an organization with 1,000,000 messages, 200,000 chat files in total and 30,000 inside the window, with and without unheld ones.
- `ChatSendPathStatementCountIntegrationTests` unchanged for a message without a file.

## Constraints

- Skills: `postgres-and-tenancy`, `chat-rules`, `omnichannel`, `identity-and-privacy`, `testing`.
- Storage rows are locked last, after the room, conversation, message or quick reply. The sweep locks only storage rows, with `SKIP LOCKED`. State the order in the PR.
- No packet, no audit entry, no log with a file, member or room name: counts only.

## Verification

Build every project you changed; build and test `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Architecture.Tests`. Run the PostgreSQL tests against a local PostgreSQL if you can; otherwise say that they ran only in CI.

## Out of scope

- Customer media (`OmniMedia`) whose message was dropped: an inbound event may wait longer than any window here.
- A file uploaded while a legal hold lasts longer than the window stays. That is accepted.
- Any change under `app/`, `ui/`, `wasm/`, `socket/` or `contracts/`.
