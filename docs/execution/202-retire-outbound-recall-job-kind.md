# 202 — Finish retiring outbound recall: drop `OutboundJobKind.Recall`, its index, constraint value, guard branch and sender branch

> **Coordinator decisions (binding):**
> - Dev phase: wire contracts may change freely, but database compatibility is kept for already-migrated staging databases: the schema change is a **new forward migration `0019_retire_outbound_recall_job_kind.sql`**. `0001_baseline.sql` is NOT edited (the runner checksums every applied script, `SqlMigrationRunner.cs:78-83`, so a baseline edit would stop a migrated database from starting). Coordinator decision.
> - Never rebase: bring in `origin/master` with `git merge origin/master`. Branch `refactor/202-retire-outbound-recall-job-kind`.
> - The executor has no Docker: Testcontainers-based tests (`tests/server/Nx.Application.Tests` integration classes, `SchemaCatalogSnapshotTests`, Zalo `PostgresFixture` tests) are left to CI; build them, and state in the PR body that they were not run.
> - Never skip a test, never raise a timeout, budget or limit, never write the abbreviation "Org" (write "Organization"), never prefix a C# type with `Nx`.
> - Prompt 201 is open: do not touch `server/Nx.Host/Program.cs`, `server/Nx.Host/Startup.cs`, `server/Nx.Host/Composition/**`, or the four Host tests that read `Program`/`Startup` source (anything under `tests/server/Nx.Host.Tests/**`).
> - Never touch `ui/`, `wasm/`, `client/`, `app/`. No `contracts/` file references `OutboundJobKind` (verified, Findings 1), so `contracts/` and `wire-manifest.v1.txt` are untouched and `WireProtocol.Version` does not change.
> - KEEP inbound recall: `MarkRecalledByProviderIdAsync`, `OmnichannelSql.MarkRecalledByProviderId`, `ZaloInboundHandler`, `ZaloInboundPayload.KindRecall`, `omni_message.recalled_at`, `IsRecalled` on `ChannelMessageWire` and the trigger `AFTER UPDATE OF ... recalled_at ...` on `omni_message`.

> **Type:** refactor
> **Scope:** `server/omnichannel` (outbound job kind, SQL, forward migration 0019), `satellites/zalo` (sender branch), tests, omnichannel skill docs
> **Depends on:** 186 (merged, #268) and 199 (merged, #275). Independent of 201.
> **Declared paths:**
> - `server/Nx.Domain/Omnichannel/OutboundJobKind.cs`
> - `server/Nx.Domain/Omnichannel/OutboundJobRecord.cs`
> - `server/Nx.Domain/Omnichannel/OutboundReclaimResult.cs`
> - `server/Nx.Domain/Omnichannel/OutboundActionDispatch.cs`
> - `server/Nx.Domain/Omnichannel/ChannelMessageRecord.cs`
> - `server/Nx.Domain/Omnichannel/InboundMessageInput.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IOutboundJobStore.cs`
> - `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Migrations/Scripts/0019_retire_outbound_recall_job_kind.sql` (new)
> - `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlMigrationRunnerHistoryIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelMessageActionStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/Snapshots/schema-catalog.txt`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMessageActionTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerOutboundSenderTests.cs`
> - `.agents/skills/omnichannel/reference/zalo-personal.md`
> - `.agents/skills/omnichannel/reference/channel-adapter-contract.md`
> - `.agents/skills/omnichannel/reference/facebook-messenger.md`
> - `.agents/skills/omnichannel/reference/inbound-pipeline-and-idempotency.md`
> - `.agents/skills/omnichannel/reference/routing-and-inbox.md`

## Context

PRs #268 (prompt 186) retired the Omnichannel `RecallMessage` packet and #275 (prompt 199) deleted `EnqueueRecallAsync`, `MarkRecalledAsync` and `InsertRecallJob`, so no code path can create an `omni_outbound_job` row with `kind = 2` any more. What is left is read-only residue: the enum member `OutboundJobKind.Recall`, the SQL fragment `SqlEnumValues.OutboundJobKindRecall`, three `IN (Recall, React)` predicates, the unique index `ux_omni_outbound_job_recall`, the value `2` in `ck_omni_outbound_job_kind`, the recall branch of the trigger `nx_omni_outbound_job_guard`, a "leftover recall job" branch in `ZaloOutboundSender`, and tests and docs that describe them. Per the owner (dev phase) none of this has to stay compatible. Customer-initiated (inbound) recall is a different feature and stays untouched.

## Findings

All facts verified on `origin/master` (`2b9c6308`) after `git fetch origin master`.

### 1. Where outbound recall still appears

- Verified: no creator exists. `git grep -n -E "EnqueueRecall|InsertRecallJob|MarkRecalledAsync" origin/master -- server satellites tests` prints nothing. The only writer of non-send jobs is `OmnichannelSql.cs:631` (`{OutboundJobKindReact}` hard-coded) and the in-memory double `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:1247` (`Kind = OutboundJobKind.React`).
- Verified: the enum member `server/Nx.Domain/Omnichannel/OutboundJobKind.cs:12-13` (`Recall = 2`, between `Send = 1` and `React = 3`).
- Verified: production readers of the member are `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs:415-420` (`if (action.Kind != OutboundJobKind.React)` fails with `action_not_supported`) and nothing else; `MessengerOutboundSender.cs:226` and `ZaloOutboundSender.cs:248` compare against `Send` only and keep working. The cast `(OutboundJobKind)reader.GetInt16(...)` in `OmnichannelDataReaderMapper.cs:139`, `PostgresMessageActionStore.cs:84`, `PostgresOutboundJobStore.cs:234,339` is unaffected (they read `Send` / the stored number).
- Verified: no `contracts/` file mentions `OutboundJobKind` (`git grep -n "OutboundJobKind" origin/master -- contracts` prints nothing), and `ConnectorCommandKind` (`server/Nx.Domain/Omnichannel/ConnectorCommandKind.cs`) already has only `StartQrLogin=1, CancelQrLogin=2, DisconnectAccount=3, ReconnectAccount=4, Seen=11`; there is **no** connector-command kind or mapper case that exists only for outbound recall (the recall and typing command handlers were deleted in 186). `ZaloCommandProcessor.cs:146-150` has no recall case. The only recall-adjacent stale text in the command area is the SQL comment (typing, not recall) at `0001_baseline.sql:1011,1013`, which is left stale on purpose (editing the baseline changes its checksum).
- Verified: SQL fragment `SqlEnumValues.OutboundJobKindRecall = "2"` at `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs:63`; its only users are `OmnichannelSql.cs:562` (`RequeueStaleOutboundJobs`: `kind IN ({OutboundJobKindRecall}, {OutboundJobKindReact})`), `:665` (`GetActionDispatch`) and `:673` (`CompleteActionJob`). `SqlEnumValuesPinTests` (`tests/server/Nx.Application.Tests/SqlEnumValuesPinTests.cs`) resolves each fragment by reflection against C# enum members, so removing the fragment and the enum member together keeps it green; `MinimumFragments = 45` (line 25) and `SqlEnumValues` declares 60 constants, so removing one is safe and the constant is **not** lowered or raised. `SqlEnumLiteralLintTests` has no `OutboundJobKind` entry (nothing to edit there).
- Verified: schema (in `0001_baseline.sql`, which stays untouched): `:966` column comment `-- 1 send, 2 recall, 3 react`; `:974` `CONSTRAINT ck_omni_outbound_job_kind CHECK (kind IN (1, 2, 3))`; `:981-984` index `ux_omni_outbound_job_recall ... WHERE kind = 2 AND state IN (1, 2, 3)`; `:1043-1046` guard branch `IF NEW.kind = 2 AND v_direction IS DISTINCT FROM 2 THEN RAISE EXCEPTION 'only outbound messages can be recalled'` inside `nx_omni_outbound_job_guard()` (`:1029-1055`, trigger `trg_omni_outbound_job_guard` BEFORE INSERT). No later script touches these (`0017_outbound_job_part.sql` only adds `part`, `ck_omni_outbound_job_part`, `ux_omni_outbound_job_send_part`). The baseline comments (`:966`, `:1027`, `:1011/1013` typing) stay stale on purpose: editing them changes the checksum.
- Verified: tests that name recall: `OmnichannelMessageActionStoreIntegrationTests.cs:66-80` (`RecallOrReactJobOnANote_FailsAtTheDatabaseLevel`, loop `new[] { 2, 3 }`), `:83-92` (`RecallJobOnAnInboundMessage_FailsAtTheDatabaseLevel_ButReactIsAllowed`, raw `InsertJobAsync(..., 2)` at line 87), helper `InsertJobAsync(Seeded, Guid, int kind)` at line 306; `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMessageActionTests.cs:91-104` (`RecallJob_IsFailedPermanently_WithoutCallingZalo`, builds `OutboundJobKind.Recall` at 95 and 97); `tests/satellites/Nx.Connector.Messenger.Tests/MessengerOutboundSenderTests.cs:264-267` (`[InlineData(OutboundJobKind.Recall)]` on `NonSendKind_FailsKindNotSupported`).
- Verified: snapshot lines that change in `tests/server/Nx.Application.Tests/Snapshots/schema-catalog.txt`: line 567 (`constraint | omni_outbound_job ck_omni_outbound_job_kind CHECK ((kind = ANY (ARRAY[1, 2, 3]))) deferrable=false validated=true`), line 635 (`function | CREATE OR REPLACE FUNCTION public.nx_omni_outbound_job_guard() ...` single long line containing the recall branch), line 1312 (`index | CREATE UNIQUE INDEX ux_omni_outbound_job_recall ...`). Line 476 (connector-command comment, typing) does NOT change. `SchemaCatalogSnapshotTests.cs:73` only asserts the function line starts with `function | CREATE OR REPLACE FUNCTION public.nx_omni_outbound_job_guard`, which stays true. `function-attrs` and `grant-function` lines (647, 667-668) stay: `CREATE OR REPLACE` keeps attributes and grants.
- Verified: stale doc text. `.agents/skills/omnichannel/reference/zalo-personal.md:61` (heading lists recall and typing), `:65` ("neither quoted, recalled nor reacted to"), `:66` (the whole **Recall.** bullet describing `UndoMessageAsync`, 24 h window, idempotent job), `:68` (customer recall bullet, still true, keep), `:69` (typing bullet, keep); `channel-adapter-contract.md:26` (`Recall = 64, // unsend outbound message`), `:50` (`RecallAsync(...)`), `:75` ("so echoes/recall/receipts"), `:84` (status machine "Recall: sent|delivered|read -> recalled only if channel has Recall"); `facebook-messenger.md:60` (capability `Recall` is off); `inbound-pipeline-and-idempotency.md:37` ("outbound send/recall/typing/connect-command jobs"); `routing-and-inbox.md:73` (already says retired) and `:79` (`Omni.Conversation: Send, Recall, ...` in the intended packet surface). Doc comments: `OutboundJobRecord.cs:43`, `OutboundReclaimResult.cs:7`, `IOutboundJobStore.cs:54`, `ChannelMessageRecord.cs:58`, `InboundMessageInput.cs:29`, `OutboundActionDispatch.cs` (record `ActionDispatch` summary), `InMemoryOmnichannelStore.cs:867` ("file that recall and reaction jobs target").

### 2. `ZaloOutboundSender` recall branch: decision = delete

- Verified: `DeliverActionAsync` is reached only from `ZaloOutboundSender.cs:248-252` (`if (job.Kind != OutboundJobKind.Send)`), and `GetActionDispatchAsync` resolves through `OmnichannelSql.GetActionDispatch` (`:665`), which after Task 1 filters `j.kind = {OutboundJobKindReact}`. With the CHECK reduced to `IN (1, 3)` a stored job has kind 1 or 3, so `action.Kind != React` is unreachable. Delete the `if (action.Kind != OutboundJobKind.React) { ... "action_not_supported" ... }` block (lines 414-420 including its comment) and fix the comment above `DeliverActionAsync` only if it mentions recall (line 407 says "React jobs", leave). Keep the null check (`dispatch_not_found`), `reaction_not_supported`, and everything below.
- Decision (do not expand): keep the `Kind` member of `ActionDispatch` (`OutboundActionDispatch.cs`) and the `j.kind` column in `GetActionDispatch`; it is a one-valued discriminator now but removing it changes the record, the SQL column list, `PostgresMessageActionStore.cs:84`, and eight test sites for no behavioural gain. Mention it in the PR body as an optional follow-up.
- Verified: after the edit, `FailAsync(..., "action_not_supported", ...)` has no remaining caller; `git grep -n "action_not_supported" -- server satellites tests` must print nothing afterwards.

### 3. Where the schema change goes: forward migration `0019` (coordinator decision)

- Verified: `SqlMigrationRunner.cs:78-83` verifies a Keccak-256 checksum per applied script, so `0001` must not change. The last script is `server/Nx.Infrastructure/Migrations/Scripts/0018_drop_quick_reply_topic.sql` (numbers 0010 and 0013-0015 do not exist; the next free number is 0019). Scripts are embedded by `Nx.Infrastructure.csproj:20` (`<EmbeddedResource Include="Migrations\Scripts\*.sql" />`), so no csproj edit is needed. The runner executes each script in one transaction and records it (`SqlMigrationRunner.cs:90-111`).
- Verified: structure to mirror. `0018` is a 3-line header (two licence comment lines, one comment naming the prompt) plus idempotent `... IF EXISTS` statements. `0017_outbound_job_part.sql` guards `ADD CONSTRAINT` with `DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = '...' AND conrelid = 'omni_outbound_job'::regclass) THEN ALTER TABLE ... ADD CONSTRAINT ...; END IF; END $$;`.
- Verified: DML precedent under forced RLS. `omni_outbound_job` is `FORCE ROW LEVEL SECURITY` and its policy needs the `nx.organization_id` setting, which a migration does not set. `0016_rename_org_to_organization.sql:68-77` does a cross-organization data fix by `ALTER TABLE room NO FORCE ROW LEVEL SECURITY; UPDATE ...; ALTER TABLE room FORCE ROW LEVEL SECURITY;` in the same transaction. Mirror exactly that for the `DELETE` (same table is not `0016`'s but the pattern is). The table has only `BEFORE INSERT` and `AFTER INSERT` triggers (`trg_omni_outbound_job_guard`, `trg_omni_outbound_job_notify`, catalog lines 1415-1416), so the `DELETE` fires none.
- Verified: which tests pin the script list (both must gain the new name, in order, after `0018_...`): `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs:75` (`EmbeddedMigrations_ExactlyTheKnownSet_ArePresent`, entries of the form `"Nx.Infrastructure.Migrations.Scripts.0018_drop_quick_reply_topic.sql"`) and `tests/server/Nx.Application.Tests/SqlMigrationRunnerHistoryIntegrationTests.cs:67` (`Migrate_EmptyDatabase_RecordsEveryKnownMigrationInOrder`, entries of the form `"0018_drop_quick_reply_topic.sql"`; Docker, CI). `Baseline_Text_IsSchemaOnly` reads only the baseline, so `DROP INDEX`, DML and `ADD CONSTRAINT` in 0019 do not trip it (its `ADD CONSTRAINT` count is for `0001` only). `NamingTests` allow-list needs no change (the new script contains no "Org" abbreviation).
- Verified (value choice): keep `React = 3` and `Send = 1`; do **not** renumber. Stored values and `SqlEnumValues.OutboundJobKindReact = "3"` stay.
- Suspected (confirm in CI): the text PostgreSQL renders for the new constraint. `CHECK (kind IN (1, 3))` should appear as `CHECK ((kind = ANY (ARRAY[1, 3])))` by analogy with catalog lines 567-568. If `SchemaCatalogSnapshotTests` prints `SCHEMA-DRIFT`, replace `schema-catalog.txt` with the text between the `SCHEMA-CATALOG-BEGIN/END` markers (the failure message says so); do not hand-guess twice.

## Tasks

### Task 1: remove the enum member, the SQL fragment and the SQL predicates

1. `server/Nx.Domain/Omnichannel/OutboundJobKind.cs`: delete the `Recall = 2` member and its doc comment. Add above `React = 3` the comment line `// Value 2 was outbound recall (retired in 202); the numbers are stored, so React keeps 3.` (a `//` comment, not a doc comment, between members).
2. `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs`: delete line 63 `public const string OutboundJobKindRecall = "2";`.
3. `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`:
   - line 562 (`RequeueStaleOutboundJobs`): `kind IN ({OutboundJobKindRecall}, {OutboundJobKindReact})` becomes `kind = {OutboundJobKindReact}`.
   - line 665 (`GetActionDispatch`): `j.kind IN ({OutboundJobKindRecall}, {OutboundJobKindReact})` becomes `j.kind = {OutboundJobKindReact}`.
   - line 673 (`CompleteActionJob`): `kind IN ({OutboundJobKindRecall}, {OutboundJobKindReact})` becomes `kind = {OutboundJobKindReact}`.
   - Do not touch `MarkRecalledByProviderId` (line 687) or any other statement.
4. Doc comments (no signature changes): `OutboundJobRecord.cs:43` "recall and react jobs reference the target message" becomes "react jobs reference the target message"; `OutboundReclaimResult.cs:7` "(never started, or an idempotent recall/reaction)" becomes "(never started, or an idempotent reaction)"; `IOutboundJobStore.cs:54` "idempotent recall/reaction jobs" becomes "idempotent reaction jobs"; `ChannelMessageRecord.cs:58` and `InboundMessageInput.cs:29` "to quote, recall or react" become "to quote or react"; read `OutboundActionDispatch.cs` and make the `ActionDispatch`/`Kind` summaries say reaction only (no recall wording left).
5. `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:867`: comment "file that recall and reaction jobs target" becomes "file that reaction jobs target". No code change (the double already creates only `React` jobs and never reads `Recall`).

### Task 2: forward migration `0019` and its pins

1. Create `server/Nx.Infrastructure/Migrations/Scripts/0019_retire_outbound_recall_job_kind.sql` with exactly this content (UTF-8, Unix newlines):

```sql
-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Outbound recall retired (prompts 186, 199, 202): no code creates a kind 2 job. Removes leftover rows, the recall index, kind 2 from the kind check and the recall branch of the guard. Idempotent.

-- omni_outbound_job is FORCE ROW LEVEL SECURITY and its policy needs the nx.organization_id GUC, which a migration does not set:
-- lift FORCE for this single cross-organization data fix and restore it immediately (same transaction, as 0016 does for room).
ALTER TABLE omni_outbound_job NO FORCE ROW LEVEL SECURITY;
DELETE FROM omni_outbound_job WHERE kind = 2;
ALTER TABLE omni_outbound_job FORCE ROW LEVEL SECURITY;

DROP INDEX IF EXISTS ux_omni_outbound_job_recall;

ALTER TABLE omni_outbound_job DROP CONSTRAINT IF EXISTS ck_omni_outbound_job_kind;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_omni_outbound_job_kind' AND conrelid = 'omni_outbound_job'::regclass) THEN
        ALTER TABLE omni_outbound_job ADD CONSTRAINT ck_omni_outbound_job_kind CHECK (kind IN (1, 3));
    END IF;
END
$$;

-- React jobs reference the TARGET message. Notes can never be the target of any job; react accepts inbound (1) or outbound (2).
CREATE OR REPLACE FUNCTION nx_omni_outbound_job_guard() RETURNS trigger
    LANGUAGE plpgsql AS $$
DECLARE
    v_direction smallint;
BEGIN
    SELECT direction INTO v_direction
    FROM omni_message
    WHERE organization_id = NEW.organization_id AND id = NEW.message_id;

    IF v_direction = 3 THEN
        RAISE EXCEPTION 'internal notes cannot be queued for outbound delivery'
            USING ERRCODE = 'check_violation';
    END IF;

    IF NEW.kind = 3 AND v_direction NOT IN (1, 2) THEN
        RAISE EXCEPTION 'only inbound or outbound messages can be reacted to'
            USING ERRCODE = 'check_violation';
    END IF;

    RETURN NEW;
END
$$;
```

   Before writing it, re-read `0001_baseline.sql:1029-1055` on the merged branch and keep the function body byte-for-byte identical except for the removed `IF NEW.kind = 2 ...` block (if the baseline body differs from the above, the baseline wins). Do not edit `0001_baseline.sql` or any other existing script. Do not re-create the trigger (`CREATE OR REPLACE FUNCTION` keeps `trg_omni_outbound_job_guard`, the function attributes and the grants).
2. `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs:75`: append `"Nx.Infrastructure.Migrations.Scripts.0019_retire_outbound_recall_job_kind.sql"` after the `0018` entry. Leave `Baseline_FinalShapes_AreFolded` unchanged (it reads the untouched baseline, including `only outbound messages can be recalled`; do not remove that assertion).
3. `tests/server/Nx.Application.Tests/SqlMigrationRunnerHistoryIntegrationTests.cs:67`: append `"0019_retire_outbound_recall_job_kind.sql"` after the `0018` entry.
4. `tests/server/Nx.Application.Tests/Snapshots/schema-catalog.txt`: the end state after all migrations: line 567 `ARRAY[1, 2, 3]` becomes `ARRAY[1, 3]`; line 635 remove the recall branch from the guard function line (remove only the `IF NEW.kind = 2 AND v_direction IS DISTINCT FROM 2 THEN RAISE EXCEPTION 'only outbound messages can be recalled' USING ERRCODE = 'check_violation'; END IF;` run and the single space before it); delete line 1312 (the `ux_omni_outbound_job_recall` index). Change no other line. On a CI `SCHEMA-DRIFT`, replace the file once with the printed catalog.

### Task 3: delete the Zalo sender's leftover-recall branch

1. `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs`: delete lines 414-420 (the comment `// Agent recall was retired in prompt 186 ...` and the `if (action.Kind != OutboundJobKind.React) { await this.FailAsync(..., "action_not_supported", ...); return; }` block). Remove a `using` only if it becomes unused (warnings are errors; `OutboundJobKind` is still used at line 248).
2. `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMessageActionTests.cs`: delete test `RecallJob_IsFailedPermanently_WithoutCallingZalo` (91-104) entirely. The remaining reaction tests (lines 113 and 126) already prove that a `React` job calls `AddReactionAsync` and that an unmappable reaction fails with `reaction_not_supported`; do not add a replacement.
3. `tests/satellites/Nx.Connector.Messenger.Tests/MessengerOutboundSenderTests.cs:265`: delete the line `[InlineData(OutboundJobKind.Recall)]`; the `React` row stays, so `NonSendKind_FailsKindNotSupported` still proves the Messenger sender refuses non-send jobs.

### Task 4: database-level tests (compiled locally, run in CI)

In `tests/server/Nx.Application.Tests/OmnichannelMessageActionStoreIntegrationTests.cs`:
1. `RecallOrReactJobOnANote_FailsAtTheDatabaseLevel` (line 66): rename to `ReactJobOnANote_FailsAtTheDatabaseLevel`; change the loop `foreach (int kind in new[] { 2, 3 })` to a single call with kind `3` (no loop), keeping the `Assert.Equal("23514", ex.SqlState)` (guard trigger `check_violation`), the `EnqueueReactionAsync` refusal and the zero-row count.
2. `RecallJobOnAnInboundMessage_FailsAtTheDatabaseLevel_ButReactIsAllowed` (line 83): rename to `RetiredKind2_FailsAtTheDatabaseLevel_ButReactIsAllowed`; keep its body (raw `InsertJobAsync(s, s.InboundMessageId, 2)` now fails on `ck_omni_outbound_job_kind`, SQL state `23514`, then kind 3 succeeds); replace the first line of its meaning in a one-line comment: `// Kind 2 (outbound recall) was retired in 202: the CHECK constraint rejects it for any message.`
3. Add one test `RetiredKind2_FailsAtTheDatabaseLevel_EvenForAnOutboundMessage` (outbound message: append one with `_stores!.OutboundMessages.AppendOutboundMessageAsync(s.Organization, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "out", null)` as at `OmnichannelMessageActionStoreIntegrationTests.cs:257`, then use its `MessageId`) asserting `PostgresException` with `SqlState == "23514"` for `InsertJobAsync(s, <outbound message id>, 2)`. This proves the constraint, not just the guard, since the removed guard branch used to be the only thing refusing kind 2 on inbound messages while an outbound target used to be accepted.

### Task 5: docs

1. `.agents/skills/omnichannel/reference/zalo-personal.md`: heading line 61 becomes `## Message actions: quote, reactions, seen (prompt 19; agent recall retired in prompt 202)`; line 65 "can be neither quoted, recalled nor reacted to" becomes "can be neither quoted nor reacted to"; replace the whole **Recall.** bullet (line 66) with `- **Agent recall: retired.** Nx does not send \`UndoMessageAsync\`: the packet (186), the enqueue path (199) and the \`outbound_job\` kind and index (202) are gone. Only the customer's own recall (next bullet) marks a message recalled.`; keep lines 68-69 unchanged.
2. `.agents/skills/omnichannel/reference/channel-adapter-contract.md`: line 26 comment becomes `// unsend outbound message; no channel implements it in v1 (agent recall retired in 202)`; line 50 keep the `RecallAsync` signature but append a trailing note in the same bullet or row text `(reserved; unused in v1)`; line 75 "echoes/recall/receipts" becomes "echoes/receipts"; line 84 sentence `Recall: sent|delivered|read → recalled only if channel has Recall.` becomes `A message becomes recalled only through the customer's own recall event (inbound), never by an agent action in v1.`
3. `.agents/skills/omnichannel/reference/facebook-messenger.md:60`: the bullet becomes `- Recall: Messenger Send API has no unsend for Page messages; agent recall is retired for every channel (202).`
4. `.agents/skills/omnichannel/reference/inbound-pipeline-and-idempotency.md:37`: "outbound send/recall/typing/connect-command jobs" becomes "outbound send and reaction jobs and connect/seen commands".
5. `.agents/skills/omnichannel/reference/routing-and-inbox.md:79`: remove `Recall, ` from `Send, Recall, Assign, ...`; line 73 stays.
6. Do not edit `contract-names.md` (its `RecallOmniMessage | removed` row stays accurate) or `docs/execution/**`.

### Task 6: prove deadness

After the edits run the greps in the Definition of done from the repository root and paste their (empty) output summary in the PR body.

## Constraints

- Skills: `do-not-do`, `csharp-aot`, `omnichannel`, `testing`, `review-gates`. 2-line PPN Systems Apache-2.0 header on any new file (none expected), explicit types (no `var`), `this.` on instance members, never prefix C# types with `Nx`/`Nalix`/`Avalonia`, never abbreviate "Organization", `-warnaserror` clean, hand-written SQL only, every statement still scoped by `organization_id`.
- Wrong fix 1: renumbering `React` to `2` or reusing the freed value `2`. Stored numbers and `SqlEnumValues.OutboundJobKindReact = "3"` stay; the gap is intentional.
- Wrong fix 2: removing inbound recall (`MarkRecalledByProviderIdAsync`, `OmnichannelSql.MarkRecalledByProviderId`, `ZaloInboundPayload.KindRecall`, `recalled_at`, the `omni_message` recalled trigger, `IsRecalled` wire fields). A customer retracting their own message must still mark it recalled.
- Wrong fix 3: editing `0001_baseline.sql` or any applied script (checksum drift stops migrated databases), or omitting the `NO FORCE`/`FORCE ROW LEVEL SECURITY` pair around the `DELETE` (under forced RLS without the `nx.organization_id` setting the statement errors or deletes nothing).
- Wrong fix 4: leaving the Zalo `action.Kind != React` guard "for safety". It becomes dead code the CHECK constraint makes unreachable; dead defensive branches are what this prompt removes.
- Wrong fix 5: raising `SqlEnumValuesPinTests.MinimumFragments`, skipping a test, or regenerating `schema-catalog.txt` by guessing more than once (hand-edit once; on CI `SCHEMA-DRIFT` replace it with the printed catalog).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Do not touch `server/Nx.Host/Program.cs`, `Startup.cs`, `server/Nx.Host/Composition/**` or `tests/server/Nx.Host.Tests/**` (prompt 201).

## Definition of done

- [ ] `git grep -n -E "OutboundJobKind\.Recall|OutboundJobKindRecall|action_not_supported" -- server satellites tests/satellites tests/server/Nx.Server.TestDoubles` prints nothing; `git grep -n "ux_omni_outbound_job_recall" -- server tests` prints only `0001_baseline.sql` (create) and `0019_retire_outbound_recall_job_kind.sql` (drop), and nothing in `Snapshots/schema-catalog.txt`.
- [ ] `server/Nx.Domain/Omnichannel/OutboundJobKind.cs` declares exactly `Send = 1` and `React = 3`; `SqlEnumValues.cs` declares `OutboundJobKindSend = "1"` and `OutboundJobKindReact = "3"` and no `OutboundJobKindRecall`; `SqlEnumValuesPinTests.EveryFragment_NamesAnEnumMemberAndEqualsItsNumericValue` still passes with `MinimumFragments` unchanged at 45.
- [ ] `git diff --stat origin/master -- server/Nx.Infrastructure/Migrations` shows exactly one added file, `0019_retire_outbound_recall_job_kind.sql`, and `0001_baseline.sql` (and every other script) is unchanged; `0019` contains `CHECK (kind IN (1, 3))`, `DROP INDEX IF EXISTS ux_omni_outbound_job_recall`, `DELETE FROM omni_outbound_job WHERE kind = 2` between `NO FORCE` and `FORCE ROW LEVEL SECURITY`, and no `NEW.kind = 2`.
- [ ] `BaselineSchemaMigrationTests.EmbeddedMigrations_ExactlyTheKnownSet_ArePresent` passes locally (script list ends with `0018_drop_quick_reply_topic.sql`, `0019_retire_outbound_recall_job_kind.sql`); `Baseline_FinalShapes_AreFolded` and `Baseline_Text_IsSchemaOnly` still pass unchanged. CI (Docker): `SqlMigrationRunnerHistoryIntegrationTests.Migrate_EmptyDatabase_RecordsEveryKnownMigrationInOrder` records 0019 last, and `SchemaCatalogSnapshotTests.Catalog_AfterMigrateFromEmpty_MatchesGolden` shows constraint `ARRAY[1, 3]`, no recall index, guard without the kind-2 branch.
- [ ] `GetActionDispatch`, `CompleteActionJob` and `RequeueStaleOutboundJobs` in `OmnichannelSql.cs` filter `kind = {OutboundJobKindReact}` (grep `OutboundJobKindReact` in that file shows `:562`, `:631`, `:665`, `:673` equivalents and no `IN (` list for the kind).
- [ ] `ZaloOutboundSender.DeliverActionAsync` contains no `action.Kind` check; `ZaloMessageActionTests` has no test named `RecallJob_IsFailedPermanently_WithoutCallingZalo` and `ReactJob_CallsReactionApiWithMappedType_AndSetsAgentReaction` and `ReactJob_WithNoneReaction_FailsPermanently_WithoutCallingZalo` pass; `MessengerOutboundSenderTests.NonSendKind_FailsKindNotSupported` has exactly one `InlineData` (`OutboundJobKind.React`) and passes.
- [ ] Inbound recall is intact: `git grep -c "MarkRecalledByProviderIdAsync" -- server tests` still lists `server/Nx.Host/Omnichannel/ZaloInboundHandler.cs`, `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresMessageStateStore.cs`, `server/Nx.Abstractions/Persistence/Omnichannel/IMessageStateStore.cs`, `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs` and `tests/server/Nx.Application.Tests/OmnichannelMessageActionStoreIntegrationTests.cs`, and `tests/architecture/Nx.Architecture.Tests/OmnichannelInboundWorkerStructureTests.cs:43` still passes.
- [ ] CI (Docker): `OmnichannelMessageActionStoreIntegrationTests.ReactJobOnANote_FailsAtTheDatabaseLevel`, `RetiredKind2_FailsAtTheDatabaseLevel_ButReactIsAllowed`, `RetiredKind2_FailsAtTheDatabaseLevel_EvenForAnOutboundMessage`, `OmnichannelClaimRecoveryStoreIntegrationTests.*` and `SchemaCatalogSnapshotTests.Catalog_AfterMigrateFromEmpty_MatchesGolden` pass; the PR body states they were not run locally.
- [ ] `NamingTests` (architecture) passes: no new "Org" abbreviation anywhere in the diff.
- [ ] No file outside `Declared paths` is in `git diff --stat origin/master`; in particular none of `server/Nx.Host/**`, `contracts/**`, `ui/**`, `wasm/**`.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, target .csproj directly, -c Release. Never run Nx.sln.
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet build tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj -c Release
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~BaselineSchemaMigrationTests|FullyQualifiedName~SqlEnumValuesPinTests|FullyQualifiedName~SqlEnumLiteralLintTests|FullyQualifiedName~OmnichannelMessageActionServiceTests"
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName!~Integration"
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(No Docker locally: the Testcontainers classes in `Nx.Application.Tests` and the Zalo `PostgresFixture` tests run in CI; state this in the PR body. Do not run `Nx.Host.Tests`: it is out of scope while 201 is open.)

## Out of scope

- Any inbound-recall change (list in the decision block), `RecallMessage` and chat recall (`ChatOpCode.RecallMessage = 0x2016`, `RoomMessageActionService`, `message.recalled_at`), the Omnichannel `RecallOmniMessage` opcode (already retired in 186, stays unused).
- Removing the `Kind` member from `ActionDispatch` and the `j.kind` column from `GetActionDispatch` (optional follow-up, Findings 2).
- Editing `0001_baseline.sql` or any existing script (including its stale comments: the `-- 1 send, 2 recall, 3 react` comment, the "kind 10 typing" comment), `WireProtocol.Version`, `contracts/**`, `wire-manifest.v1.txt`.
- `server/Nx.Host/**` (prompt 201 open: `Program.cs`, `Startup.cs`, `Composition/**`, the four Host tests that read their source), `ui/`, `wasm/`, `client/`, `app/`, deploy and CI files, `Nx.sln`, `docs/execution/**`.
- The `ChannelCapabilities.Recall` flag in the illustrative adapter contract is only annotated, not removed (verified: `ChannelCapabilities` does not exist in `server`, `satellites` or `contracts`).
