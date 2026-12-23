# 533 — Find the message of a file by index

> **Type:** perf
> **Scope:** chat
> **Depends on:** none (master holds #695)
> **Declared paths:**
> - `docs/execution/533-message-attachment-index.md`
> - `server/Nx.Infrastructure/Migrations/Scripts/0044_message_attachment_index.sql`
> - `server/Nx.Infrastructure/Persistence/StorageSql.cs`, only if the plan of task 2 needs it
> - `tests/server/**`

## Findings

1. No index on `message` serves a lookup by `attachment_object_id`. `omni_message` has one (`ix_omni_message_attachment_object`), `message` does not: see the `message` indexes in `0001_baseline.sql`, `0005_retention_purge.sql` and `0031_chat_read_indexes.sql`, and `Snapshots/schema-catalog.txt`.
2. `StorageSql.IsObjectReferencedByMessage` runs for each file sent to a chat room (`MessageAttachmentResolver.ResolveAsync`). For a new file the answer is "no", so PostgreSQL reads every message of the organization before the send goes on.
3. The same test, `NOT EXISTS (SELECT 1 FROM message x WHERE x.organization_id = $1 AND x.attachment_object_id = s.id)`, is in `RetentionSql.QueueUnreferencedChatAttachments`, `RetentionSql.QueueRecalledChatAttachments` and `DataSubjectSql.Erasure.cs`.
4. Finding 2 comes from reading the SQL and the schema. Nobody has measured it yet: task 1 does.

## Tasks

1. Measure first: `EXPLAIN (ANALYZE, BUFFERS)` of `IsObjectReferencedByMessage` for an object no message holds, with 1,000,000 messages in one organization, 2 % of them with a file, as `nx_app` with row-level security in force. If it does not read the whole organization, stop and report that instead of adding an index.
2. Migration `0044`: a partial index on `message (organization_id, attachment_object_id) WHERE attachment_object_id IS NOT NULL`, with the comment style of the neighbouring migrations. Each of the four statements must use it; change a statement only if its plan does not.
3. Update the tests pinned to the migration set and the schema snapshot (skill `postgres-and-tenancy`).

## Definition of done

- Plans before and after for finding 2 and for the two retention statements, in the PR, with row counts and buffers.
- A PostgreSQL test that fails without the index: the plan of `IsObjectReferencedByMessage` names it. If the repository already has a pattern for plan tests, use it; if not, the schema snapshot is the guard and the PR says so.
- The cost on the write side, measured: inserting 10,000 messages without a file and 10,000 with one, before and after.

## Constraints

- Skills: `postgres-and-tenancy`, `chat-rules`, `testing`.
- No change of behaviour, no packet, no other index.

## Verification

Build and test `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Architecture.Tests`. Run the PostgreSQL tests against a local PostgreSQL if you can; otherwise say that they ran only in CI.

## Out of scope

- Deleting chat files that were uploaded and never sent: a later prompt, which needs this index.
- `omni_quick_reply.attachment_object_ids`.
