# 171 — Make recall and retention purge consistent: delete recalled blobs, correct `mention_count`, pin the moderator capability matrix

> **Coordinator decisions (binding):**
> - **D1–D8 are accepted as written.**
>   - The grace period is 1 hour.
>   - `mention_count` is recomputed, not decremented.
>   - The Member role is unchanged; only the matrix test and the doc are added.
> - **Numbers:** migration **`0012_storage_object_recalled_index.sql`**. No packet, `AuditAction` or permission.
> - **Start condition:** start only once PR #222 (157) is on master, and branch from that master.
>   - After merging master, keep both `StorageObjectStatus.PendingDelete = 3` and `Recalled = 4`, and never renumber.
>   - Reactions purge is handled by 168 (amended), so do not duplicate it.
> - **Architecture budgets:** never raise numeric budgets in `tests/architecture/**`, and add no new partials on pinned types.
> - **Merging:** merge origin/master often and never rebase. 168 edits the same recall transaction, so keep both sides.


> **Decisions (D1–D8 are recommended defaults; the owner may overrule them before or during review, record the outcome in the PR description):**
> - **D1 — grace before a recalled attachment is deleted:** **1 hour**, a constant `RetentionPurgeService.RecalledAttachmentGrace = TimeSpan.FromHours(1)`, measured from the recall time. Recall has no "un-recall", so the only reason for a grace is the last presigned download URL a client may still hold (`StorageDomainPolicy.TicketLifetime` = 5 minutes, `server/Nx.Domain/Storage/StorageDomainPolicy.cs:35`); 1 hour is 12 times that and equals the default `RetentionPolicy.ExpiredMessageGrace`. A test pins `RecalledAttachmentGrace > 2 * TicketLifetime`. It is NOT added to `RetentionPolicy`/`RetentionOptions` (that would change a positional record and every caller); a per-organization knob is a later prompt. Alternative not built: delete immediately at recall (needs an S3 call inside the recall transaction, which `server/` must never do) or a 24 h grace (keeps PDP-erased content longer for no benefit).
> - **D2 — where the recall time lives:** **reuse `storage_object.purge_requested_at`** (column from `0005_retention_purge.sql`). 157's `RetireRecalledAttachmentObject` additionally stamps it with the recall time, so no new column is needed. A legacy `Recalled` row with `purge_requested_at IS NULL` is due immediately. Alternative not built: a new `recalled_at` column (needs a migration with a data decision for old rows).
> - **D3 — one delete queue, two states:** the purge job first **promotes** due `Recalled = 4` rows to `PendingDelete = 3` (setting `purge_requested_at` only if null, `purge_attempts = 0`, `purge_next_attempt_at = now`) and the existing step 4 (`DeleteQueuedObjectsAsync`: `IStoredObjectInspector.DeleteAsync`, row removed only after a confirmed delete, `2^n` minute backoff capped at 6 h) deletes them. The promotion statement batches with `LIMIT` and `FOR UPDATE ... SKIP LOCKED`, skips organizations and rooms under legal hold, and is idempotent (a second run finds no `Recalled` row due). Alternative not built: a second delete loop that works directly on status 4 (duplicates backoff, legal-hold and confirmation logic).
> - **D4 — `mention_count` correction: recompute, not decrement.** Verified that 157 already decrements the count on recall (`DecrementMentionCountsForRecall`), but retention purge does not correct it at all, and a blind decrement is wrong whenever `MarkRoomRead` already excluded the message (expired) from a recompute: it would subtract twice. Both paths therefore use ONE idempotent statement, `RecomputeMentionCounts`, that applies the same predicate as `MarkRoomRead` to exactly the affected `(room, member)` pairs, in the same transaction, after the mention rows are deleted. 157's decrement constant is removed. Alternative not built: decrement in the purge transaction (breaks idempotency and double-counts).
> - **D5 — the `@all` counter needs no code.** It is not stored: `SyncRooms` computes `all_mentions_capped` live from `message.mention_all` and already excludes recalled, expired and cleared rows (`ChatSql.cs:~193-206`). Only regression tests are added.
> - **D6 — one migration `0012_storage_object_recalled_index.sql`:** a single `CREATE INDEX IF NOT EXISTS` partial index so the promotion scan does not read every `storage_object` row of an organization each pass (the `PendingDelete` queue got the same index in `0005`). No data is rewritten. Alternative not built: no migration (works, but scans the whole table per organization per pass).
> - **D7 — Member role and `chat.message.delete_any`: no code change.** Verified: only Owner (`WildcardAll`) and Administrator (`chat.*`) hold it; the system Member role does not, so a room Moderator whose organization role is Member cannot recall others' messages (`RoomAuthorizer.CanRemoveOthersMessages` needs the permission AND the room role). That is the intended two-gate model, and a catalog edit would not reach existing organizations anyway because `IdentitySql.EnsureSystemRole` is `ON CONFLICT (organization_id, slug) DO NOTHING`. Organizations that want moderators to remove messages create a custom role holding the permission (157 already tests this). This prompt only pins the matrix with tests and documents it.
> - **D8 — reactions (168) interaction: note only, nothing implemented here.** Prompt 168 adds `message_reaction` with `ON DELETE CASCADE` and says retention purge "relies on" it. That is **wrong for the shipped purge**: 158 tombstones messages and never `DELETE`s them (`RetentionSql.cs`, class summary), so the cascade never fires and reactions of purged messages would survive (PDP minimisation gap). The 168 recall path does delete its reactions. Follow-up (separate prompt, or a 168 amendment before it executes): the two tombstone statements must also delete `message_reaction` rows of their victims. Recorded in the PR description and in `chat-domain/reference/search-retention-oversee.md`.

> **Type:** fix
> **Scope:** `server/chat` + `server/retention` (persistence, application, tests, skill docs)
> **Depends on:** **157 (internal chat edit/recall, PR #222) merged on `origin/master`**: this prompt edits `ChatSql.MessageActions.cs`, `PostgresMessageMutationStore.RecallMessageAsync` and reads `StorageObjectStatus.Recalled = 4`, none of which exist on master without 157. **158 (retention purge)** is already on master (`ea156056`, `0005_retention_purge.sql`). Do not start before 157 is merged. Conflict risk: 168 edits `PostgresMessageMutationStore.cs` (recall transaction) and 169 lists "`mention_count` correction on recall/purge" as its follow-up; merge `origin/master` before starting and before the final push, never rebase, keep both sides on a conflict.
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/0012_storage_object_recalled_index.sql` (new)
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs` (only the expected-resource list in `EmbeddedMigrations_ExactlyTheKnownSet_ArePresent`)
> - `tests/server/Nx.Application.Tests/SqlMigrationRunnerHistoryIntegrationTests.cs` (only the expected script-name list)
> - `server/Nx.Infrastructure/Persistence/Chat/ChatSql.MessageActions.cs` (157's file: remove `DecrementMentionCountsForRecall`, add `LockMentionTargets` + `RecomputeMentionCounts`, extend `RetireRecalledAttachmentObject`)
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresMessageMutationStore.cs` (157's file: only the recall block)
> - `server/Nx.Infrastructure/Persistence/Retention/RetentionSql.cs`
> - `server/Nx.Infrastructure/Persistence/Retention/PostgresRetentionStore.cs`
> - `server/Nx.Abstractions/Persistence/Retention/IRetentionStore.cs`
> - `server/Nx.Application/Retention/RetentionPurgeService.cs`
> - `tests/server/Nx.Application.Tests/RetentionPurgeServiceTests.cs` (new cases; compile-fix of its `IRetentionStore` fake)
> - `tests/server/Nx.Application.Tests/PostgresRecalledAttachmentPurgeIntegrationTests.cs` (new)
> - `tests/server/Nx.Application.Tests/MentionCountConsistencyIntegrationTests.cs` (new)
> - `tests/server/Nx.Application.Tests/SystemRoleMessageModerationMatrixTests.cs` (new)
> - any other file under `tests/server/**` that implements `IRetentionStore` and stops compiling (compile-fix only: add the new member)
> - `.agents/skills/chat-domain/reference/message-lifecycle.md` (only the "Effect, in one transaction" bullet of `## Recall`, plus one sentence on the moderator matrix)
> - `.agents/skills/chat-domain/reference/search-retention-oversee.md` (only the purge-job bullet and the attachment-queue bullet)

## Context

157 lets members recall a message: it clears the body and attachment columns, retires the attachment's `storage_object` to `Recalled = 4` (downloads are denied because only `Committed` objects are served) and "the physical purge is a separate sweep". That sweep does not exist: the 158 purge job only queues objects of messages it tombstones itself, so recalled blobs would stay in S3 forever, which defeats the point of recall under Vietnam PDP Law 91/2025 data minimisation. Separately, `room_member.mention_count` is a denormalised counter that only `MarkRoomRead` recomputes: 157 decrements it on recall, but the retention purge deletes `message_mention` rows without touching the counter (the chat-domain note says "`mention_count` is not corrected"), so a member keeps a mention badge for a message that no longer exists until they next mark the room read. This prompt closes both gaps with no new wire packet, permission or `AuditAction`, adds one small index migration, records the interaction with the not-yet-executed reactions prompt (168), and settles the Member-role moderator question by evidence. Locked decisions that apply: `AGENTS.md` (hand-written SQL, per-organization isolation with forced RLS, server projects forbid `System.Security.Cryptography`, Native AOT, no E2EE) and the `chat-domain` skill (one transaction per mutation, tombstones keep `seq` continuity, publish only after commit).

## Findings

- Verified (on `origin/feat/157-internal-chat-edit-and-recall-message`, `StorageObjectStatus.cs`): the enum there is `Pending = 1`, `Committed = 2`, `Recalled = 4`; `PendingDelete = 3` exists only on `origin/master` (`server/Nx.Domain/Storage/StorageObjectStatus.cs`). `SqlEnumValues` on the 157 branch has `StorageObjectStatusRecalled = "4"`; on master it has `StorageObjectStatusPendingDelete = "3"`. After 157 merges, both exist (157 deliberately skipped `3`); if the merge dropped one, restore it, never renumber.
- Verified (157 branch, `ChatSql.MessageActions.cs`): `RetireRecalledAttachmentObject` is `UPDATE storage_object SET status = 4 WHERE organization_id = $1 AND room_id = $2 AND id = $3 AND purpose = chat-attachment AND status = Committed` (takes three parameters and records no time); `PostgresMessageMutationStore.RecallMessageAsync` runs it only when the locked message had `attachment_object_id` (`locked.AttachmentObjectId`), after `ApplyMessageRecall` nulls the message's reference, so the link from message to blob is gone after recall.
- Verified (master, `RetentionSql.cs`, `StorageSql.cs`, `RetentionPurgeService.cs`): the purge queue is `storage_object.status = 3` with `purge_requested_at`, `purge_attempts`, `purge_next_attempt_at` (`0005_retention_purge.sql`, index `ix_storage_object_pending_delete ... WHERE status = 3`). `QueueUnreferencedChatAttachments` only moves `Committed` rows. `ListObjectsPendingDeletion` and `CompleteObjectDeletion` filter `status = PendingDelete` only, so a `Recalled` row is never listed or deleted today. `DeleteQueuedObjectsAsync` deletes at most `ObjectsPerPass = 100` per organization per pass through `IStoredObjectInspector.DeleteAsync` and removes the row only when the delete is confirmed. `Program.cs` constructs `RetentionPurgeService` with six arguments plus batch size (`server/Nx.Host/Program.cs:~324`): this prompt must not change that constructor.
- Verified (master): the tombstone statements `TombstoneExpiredMessages` and `TombstoneClearedMessages` select victims `FOR UPDATE OF m SKIP LOCKED`, clear body/attachment columns, delete the victims' `message_mention` rows in a CTE `mentions AS (DELETE ... RETURNING 1)`, and finish with `SELECT attachment_object_id FROM tomb;` (one row per tombstoned message). `PostgresRetentionStore.RunTombstoneAsync` counts messages as the number of rows of that final select. The counter `room_member.mention_count` is not touched, and `mod_seq` is not bumped.
- Verified (157 branch, `ChatSql.MessageActions.cs:53-63`): recall deletes the message's mention rows `RETURNING member_id`, then `DecrementMentionCountsForRecall` runs `mention_count = GREATEST(0, mention_count - 1)` for those members where `last_read_seq < seq AND cleared_before_seq < seq`. `ChatSql.cs:~140-166` `MarkRoomRead` recomputes `mention_count` from `message_mention JOIN message` over `seq > GREATEST(last_read_seq, LEAST($4, last_seq), cleared_before_seq)` excluding recalled and `expires_at <= now()` rows. Therefore a decrement after such a recompute subtracts a message that was already excluded (double decrement). `SyncRooms` returns the stored `rm.mention_count` as is, so an uncorrected value is visible to clients.
- Verified (same file, `SyncRooms`): `all_mentions_capped` is computed live from `message.mention_all` with `recalled_at IS NULL`, `expires_at` not passed, `seq > GREATEST(last_read_seq, cleared_before_seq)` and `LIMIT 100`; `@all` is never stored per member (`message-lifecycle.md`, "Mentions and notifications"). Purged rows are either expired or below every member's `cleared_before_seq`, so they are already excluded. Existing coverage: `ChatReadVisibilityStoreIntegrationTests.SyncRooms_UnreadAndAllMentionCounts_ExcludeExpiredAndClearedMessages`.
- Verified (`IdentitySql.cs:137-143`, `SystemRoleCatalog.cs`, `RoomAuthorizer.cs:~225-243`, `Permissions.cs:75`): `chat.message.delete_any` is held by Owner (`Permissions.WildcardAll`) and Administrator (`"chat.*"`) only; Member, Guest, Read Only, Omnichannel Agent, Supervisor and Auditor do not hold it. `CanRemoveOthersMessages` returns false for a Direct room, a non-member, or a caller without the permission, and otherwise requires room role Moderator/Owner or organization role Admin/Owner. `EnsureSystemRole` is `ON CONFLICT (organization_id, slug) DO NOTHING`, so editing `SystemRoleCatalog` never changes the stored permissions of an existing organization. 157 `RoomMessageActionServiceTests.cs:~348-351` already states "The system Member role does not grant delete_any; a custom role does".
- Verified (168 prompt, `origin/feat/168-internal-chat-emoji-reactions:docs/execution/168-internal-chat-emoji-reactions.md`): migration `0009_message_reaction.sql` with `FOREIGN KEY (organization_id, room_id, message_id) REFERENCES message ... ON DELETE CASCADE`, test `HardDeleteOfMessage_CascadesReactions` "simulating retention purge", and Parallel-work text "158 ... relies on `ON DELETE CASCADE`". Combined with the tombstone-never-delete rule above, the cascade does not fire for a purge. 168 is not executed yet; this prompt changes nothing for it.
- Verified: the architecture tests do not pin `RetentionSql`, `PostgresRetentionStore`, `RetentionPurgeService` or `ChatSql.MessageActions.cs` line counts (`git grep` of those names under `tests/architecture` is empty on master); `ChatPersistenceStructureTests` guards namespaces only. Still run the architecture project and never raise a number in it.
- Suspected: another message or an `omni_message` may still reference a recalled message's object (the 158 queue guards against this with two `NOT EXISTS` checks, 157 retires unconditionally). The promotion statement repeats those checks, so such a row stays `Recalled` and is not deleted; confirm by the test `RecalledAttachment_StillReferencedByAnotherMessage_IsNotPromoted` and record the outcome in the PR description (a row that can never be promoted is a 157 follow-up, not fixed here).
- Suspected: a test double elsewhere implements `IRetentionStore` (the unit tests use a fake inside `RetentionPurgeServiceTests.cs`). Confirm with `git grep -n "IRetentionStore" tests`; add the new member as a compile fix only.

## Key decisions (record them in the PR description)

1. **D1–D8** as in the header block, each with the alternative that was not built.
2. **State machine of an attachment object:** `Committed (2)` -> recall -> `Recalled (4)` with `purge_requested_at = recall time` -> due after `RecalledAttachmentGrace` -> `PendingDelete (3)` -> `IStoredObjectInspector.DeleteAsync` confirmed -> row deleted. Every state except `Committed` denies downloads (`StorageService` serves `Committed` only).
3. **Mention-count targets:** a set of `(room_id, member_id)` pairs, de-duplicated in code, passed as two parallel `uuid[]` arrays and joined with `unnest($2::uuid[], $3::uuid[])`. Order of statements in the transaction: (a) delete the mention rows `RETURNING room_id, member_id`; (b) lock the affected `room_member` rows `ORDER BY room_id, member_id FOR UPDATE` (recall: blocking, it already holds the room row lock through `AllocateNextRoomSeq`; purge: `SKIP LOCKED`, so purge never waits behind or deadlocks with a concurrent send or `MarkRoomRead`); (c) recompute for exactly the pairs (b) returned. A pair skipped by `SKIP LOCKED` keeps its old value and is healed by the next `MarkRoomRead` (which is a full recompute); this is accepted and tested. The lock and the recompute are two statements on purpose: the second takes a fresh snapshot after the lock, so a send that committed in between is counted.
4. **Clock:** both statements take the clock as a parameter (`$4::timestamptz`), never `now()` (recall: `nowUtc`; purge: the pass `now`), matching the rest of retention.
5. **Messages counted by the tombstone reader stay messages.** The two tombstone statements return one row per message AND one row per deleted mention pair, told apart by a non-null second column; `TombstoneBatchResult.MessagesTombstoned` must still equal the number of tombstoned messages.

## Tasks

Implement in this order, one commit per numbered group, building after each.

1. **Migration `0012_storage_object_recalled_index.sql`** (two-line SQL license header like `0005`; idempotent):
   ```sql
   CREATE INDEX IF NOT EXISTS ix_storage_object_recalled
       ON storage_object (organization_id, purge_requested_at)
       WHERE status = 4;
   ```
   Update the two expected-migration lists in `BaselineSchemaMigrationTests.cs` and `SqlMigrationRunnerHistoryIntegrationTests.cs` (the list is ordinal-sorted; keep names other prompts appended). Re-check `0012` is free at merge time (`git ls-tree --name-only origin/master server/Nx.Infrastructure/Migrations/Scripts/`); renumber only on a collision.
2. **Shared SQL in `ChatSql.MessageActions.cs`** (every statement keeps the literal `organization_id`; `SqlTenantIsolationGuardTests` must stay green with no allowlist entry):
   1. `RetireRecalledAttachmentObject`: add `purge_requested_at = $4::timestamptz` to the `SET` (status stays `{StorageObjectStatusRecalled}`; keep the `status = Committed` guard).
   2. Delete `DecrementMentionCountsForRecall`.
   3. Change `DeleteRecalledMessageMentions` to `RETURNING room_id, member_id`.
   4. Add `LockMentionTargets`: `SELECT rm.room_id, rm.member_id FROM room_member rm JOIN unnest($2::uuid[], $3::uuid[]) AS t(room_id, member_id) ON rm.room_id = t.room_id AND rm.member_id = t.member_id WHERE rm.organization_id = $1 ORDER BY rm.room_id, rm.member_id FOR UPDATE OF rm;`
   5. Add `RecomputeMentionCounts`:
      ```sql
      UPDATE room_member rm
      SET mention_count = (
          SELECT count(*)::integer
          FROM message_mention mm
          JOIN message m
            ON m.organization_id = mm.organization_id AND m.room_id = mm.room_id AND m.seq = mm.seq
          WHERE mm.organization_id = rm.organization_id
            AND mm.room_id = rm.room_id
            AND mm.member_id = rm.member_id
            AND mm.seq > GREATEST(rm.last_read_seq, rm.cleared_before_seq)
            AND m.recalled_at IS NULL
            AND (m.expires_at IS NULL OR m.expires_at > $4::timestamptz))
      FROM unnest($2::uuid[], $3::uuid[]) AS t(room_id, member_id)
      WHERE rm.organization_id = $1 AND rm.room_id = t.room_id AND rm.member_id = t.member_id;
      ```
      Keep it textually aligned with `MarkRoomRead`'s predicate; a test (`RecomputeMentionCounts_AgreesWithMarkRoomRead_ForTheSameRoomState`) enforces equal results.
3. **`PostgresMessageMutationStore.RecallMessageAsync`** (touch only the recall block; keep lock order, statuses, audit and publish order):
   1. Pass `nowUtc` as the fourth parameter of `RetireRecalledAttachmentObject`.
   2. Read `(room_id, member_id)` from `DeleteRecalledMessageMentions` (room id is always the recalled message's room, so a `List<Guid>` of member ids plus the single `roomId` is enough).
   3. Replace the `DecrementMentionCountsForRecall` call: when `mentioned.Count > 0`, run `LockMentionTargets` (blocking) with `roomIds = [roomId] repeated mentioned.Count times` and `memberIds = mentioned`, then `RecomputeMentionCounts` for the pairs the lock returned, with `$4 = nowUtc`. Same transaction, before `CommitAsync`; every non-`Updated` exit still returns without committing.
4. **Purge SQL (`RetentionSql.cs`).**
   1. In both `TombstoneExpiredMessages` and `TombstoneClearedMessages`: change the `mentions` CTE to `RETURNING mm.room_id, mm.member_id` and the final select to `SELECT t.attachment_object_id, NULL::uuid AS mention_room_id, NULL::uuid AS mention_member_id FROM tomb t UNION ALL SELECT NULL::uuid, x.room_id, x.member_id FROM mentions x;`. Change nothing else in these statements (victim selection, `SKIP LOCKED`, legal-hold predicates, idempotency predicate).
   2. Add `LockMentionTargetsSkipLocked`: identical to `ChatSql.LockMentionTargets` with `FOR UPDATE OF rm SKIP LOCKED`.
   3. Add `RecomputeMentionCounts` by referencing `ChatSql.RecomputeMentionCounts` (`internal const string RecomputeMentionCounts = ChatSql.RecomputeMentionCounts;`; both classes are in the same assembly) so the predicate exists once.
   4. Add `QueueRecalledChatAttachments` (`$"""` raw string using `SqlEnumValues`):
      ```sql
      WITH due AS (
          SELECT s.id
          FROM storage_object s
          WHERE s.organization_id = $1::uuid
            AND s.purpose = {StorageObjectPurposeChatAttachment}
            AND s.status = {StorageObjectStatusRecalled}
            AND COALESCE(s.purge_requested_at, '-infinity'::timestamptz) <= $2::timestamptz
            AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = s.organization_id AND o.legal_hold)
            AND (s.room_id IS NULL OR NOT EXISTS (
                    SELECT 1 FROM room r WHERE r.organization_id = s.organization_id AND r.id = s.room_id AND r.legal_hold))
            AND NOT EXISTS (SELECT 1 FROM message x WHERE x.organization_id = $1::uuid AND x.attachment_object_id = s.id)
            AND NOT EXISTS (SELECT 1 FROM omni_message o2 WHERE o2.organization_id = $1::uuid AND o2.attachment_object_id = s.id)
          ORDER BY s.purge_requested_at NULLS FIRST, s.id
          LIMIT $4::integer
          FOR UPDATE OF s SKIP LOCKED
      )
      UPDATE storage_object s
      SET status = {StorageObjectStatusPendingDelete},
          purge_requested_at = COALESCE(s.purge_requested_at, $3::timestamptz),
          purge_attempts = 0,
          purge_next_attempt_at = $3::timestamptz
      FROM due d
      WHERE s.organization_id = $1::uuid AND s.id = d.id AND s.status = {StorageObjectStatusRecalled};
      ```
      `$2` is `recalledBefore` (`now - RecalledAttachmentGrace`), `$3` is `now`, `$4` the limit. Row count of the `UPDATE` is the promoted count.
5. **Port, store, service.**
   1. `IRetentionStore`: add `Task<int> QueueRecalledAttachmentsAsync(OrganizationId organizationId, DateTimeOffset recalledBefore, DateTimeOffset now, int limit, CancellationToken ct = default);` with a `<summary>` doc ("promotes due `Recalled` chat-attachment objects to the delete queue; returns the number promoted").
   2. `PostgresRetentionStore`: implement it with the statement from 4.4 through `this.OpenAsync(...)` (transaction-local statement timeout, `ExecuteNonQueryAsync`, `CommitAsync`). In `RunTombstoneAsync` read the three-column rows: `reader.IsDBNull(1)` means a message row (`messages++`, and add `ReadNullableGuidAsync(0)` to `attachmentIds` as today); otherwise add `(room, member)` to a `HashSet<(Guid, Guid)>`. After the attachment queueing, when the set is non-empty run `LockMentionTargetsSkipLocked` with the two arrays, collect the returned pairs, and run `RecomputeMentionCounts` with `$4 = now.ToUniversalTime()` for them, all before the caller's `CommitAsync`. Keep `TombstoneBatchResult` unchanged.
   3. `RetentionPurgeService`: add `public static readonly TimeSpan RecalledAttachmentGrace = TimeSpan.FromHours(1);` and, between current step 3 and step 4 (before `DeleteQueuedObjectsAsync`), a loop `for (int batch = 0; batch < _maxBatches; batch++)` calling `_retention.QueueRecalledAttachmentsAsync(organizationId, now - RecalledAttachmentGrace, now, _batchSize, ct)`, adding the result to `queued`, and breaking when the result is below `_batchSize`. Do not change the constructor, `RetentionPassResult`, the log methods or `Program.cs`.
6. **Chat-domain docs.** `message-lifecycle.md` `## Recall`: replace "decrement mention counters" with "recompute `mention_count` for the members whose mention rows were deleted (same transaction)" and "the physical purge is a separate sweep" with "the purge job promotes the object to the delete queue 1 hour after the recall and deletes the blob"; add one sentence under the recall paragraph: "`chat.message.delete_any` is held by the Owner and Administrator system roles only; a room Moderator with the Member system role cannot remove others' messages unless the organization assigns a custom role holding the permission (system-role rows of existing organizations are never rewritten)." `search-retention-oversee.md`: delete "`mention_count` is not corrected." and state that the purge recomputes it for the members whose mention rows it deletes (rows locked by a concurrent writer are skipped and healed by the next `MarkRoomRead`); extend the attachment-queue bullet with the `Recalled (4)` -> `PendingDelete (3)` promotion and its grace; add one sentence that tombstoned messages are not deleted, so any table that relies on `ON DELETE CASCADE` from `message` (the planned `message_reaction`) is NOT cleaned by the purge and needs an explicit delete. Touch nothing else.

## Tests (names are binding)

Unit (`tests/server/Nx.Application.Tests/RetentionPurgeServiceTests.cs`, fake `IRetentionStore`):
- `Pass_PromotesRecalledAttachments_UsingNowMinusRecalledGraceAsCutoff_BeforeDeletingTheQueue`
- `Pass_RecalledPromotion_StopsBatchingWhenBatchIsShort_AndCapsBatchesPerCall`
- `Pass_RecalledPromotion_CountsPromotedObjectsIntoObjectsQueued`
- `Pass_LegalHoldOrganization_NeverCallsQueueRecalledAttachments`
- `RecalledAttachmentGrace_IsMoreThanTwiceTheDownloadTicketLifetime`
- existing 158 cases must still pass unchanged.

Recalled blobs, Testcontainers (`PostgresRecalledAttachmentPurgeIntegrationTests`, `[Trait("Category","Integration")]`, copy the `InitializeAsync` RLS-bound `nx_runtime` pattern and `FakeStoredObjectInspector` of `PostgresRetentionPurgeIntegrationTests`; recall through the real `PostgresMessageMutationStore`):
- `Recall_StampsPurgeRequestedAtWithRecallTime_AndStatusIsRecalled`
- `RecalledAttachment_BeforeGrace_StaysRecalledAndInspectorNotCalled`
- `RecalledAttachment_AfterGrace_IsPromotedToPendingDeleteWithQueueColumns` (`status = 3`, `purge_attempts = 0`, `purge_next_attempt_at = now`, `purge_requested_at` still the recall time)
- `RecalledAttachment_FullPass_DeletesBlobThroughInspectorThenRemovesRow`
- `RecalledAttachment_InspectorFails_KeepsRowPendingDeleteWithBackoff`
- `RecalledAttachment_SecondPass_IsNoOpWithSameRowCounts`
- `RecalledAttachment_LegacyRowWithNullPurgeRequestedAt_IsDueImmediately`
- `RecalledAttachment_LegalHoldOrganization_StaysRecalled` and `RecalledAttachment_LegalHoldRoom_StaysRecalled`
- `RecalledAttachment_RowLockedByAnotherTransaction_IsSkippedThenPromotedOnceUnlocked`
- `RecalledAttachment_BatchLimit_PromotesAtMostLimitPerCall`
- `RecalledAttachment_StillReferencedByAnotherMessage_IsNotPromoted`
- `RecalledAttachment_OtherOrganizationSameShape_IsUntouchedByThisOrganizationsPass` (org B row `Recalled` and due stays `Recalled`; org A's promoted)
- `RecalledAttachment_DownloadAuthorization_IsDeniedInRecalledAndInPendingDeleteState`
- `Migration_0012_AppliedTwice_NoError_AndIndexExists` (`pg_indexes` contains `ix_storage_object_recalled`)

`mention_count`, Testcontainers (`MentionCountConsistencyIntegrationTests`, `SendPathHarness` pattern of `MessageMutationStoreIntegrationTests`; purge cases run `RetentionPurgeService` as above):
- `Recall_UnreadMentionedMember_CountDropsByOne`
- `Recall_MentionedMemberAlreadyRead_CountUnchanged`
- `Recall_MentionedMemberWhoClearedHistoryPastIt_CountUnchanged`
- `Recall_OneOfTwoUnreadMentions_LeavesCountOne`
- `Recall_MessageAlreadyExcludedByEarlierMarkRoomRead_DoesNotDoubleDecrement` (the case a decrement gets wrong: expired-then-recalled message whose count a `MarkRoomRead` recompute already lowered)
- `Recall_RollbackPaths_LeaveMentionCountAndMentionRowsUnchanged` (NotAuthor and NoOp exits)
- `Purge_ExpiredMessageMentioningUnreadMember_MentionCountRecomputedToZero`
- `Purge_ExpiredMessage_OtherUnreadMentionRemains_CountIsOne`
- `Purge_ClearedHistory_RecomputesCountsOfMentionedMembers`
- `Purge_SecondRun_LeavesMentionCountsUnchanged` (idempotent)
- `Purge_MemberRowLockedByConcurrentTransaction_IsSkippedAndHealedByNextMarkRoomRead`
- `Purge_TombstoneBatch_MessagesTombstonedCountsMessagesNotMentionRows` (message with three mentions: `MessagesTombstoned = 1`)
- `Purge_MentionRecompute_IsOrganizationScoped` (org B room with identical ids and shape keeps its `mention_count` and mention rows)
- `RecomputeMentionCounts_AgreesWithMarkRoomRead_ForTheSameRoomState`
- `SyncRooms_AllMentionCountCapped_ExcludesRecalledMessage`
- `SyncRooms_AllMentionCountCapped_ExcludesPurgedMessage` (D5 regression: an `@all` message that is recalled or purged is not counted)

Role matrix (`SystemRoleMessageModerationMatrixTests`, no database except the last case):
- `SystemRoles_ChatMessageDeleteAny_IsHeldOnlyByOwnerAndAdministrator` (iterate `SystemRoleCatalog.CreateSystemRoles`, evaluate with the real permission compiler/`EffectivePermissionSet`, wildcard-aware)
- `RoomAuthorizer_CanRemoveOthersMessages_RoomModeratorWithMemberRole_IsFalse`
- `RoomAuthorizer_CanRemoveOthersMessages_RoomModeratorWithCustomRoleHoldingDeleteAny_IsTrue`
- `RoomAuthorizer_CanRemoveOthersMessages_AdminWhoIsPlainRoomMember_IsTrue_AndDirectRoomIsFalse`
- `EnsureSystemRole_SecondSeedWithDifferentPermissions_KeepsStoredPermissions` (Testcontainers, `[Trait("Category","Integration")]`: documents why a catalog edit does not reach existing organizations)

## Constraints

- **Org isolation (`chat-domain`, `identity-and-deployment`, `do-not-do`, `testing`).** Every new or changed statement filters by `organization_id` and by `room_id` or `id`/`member_id`, runs inside `OrganizationDbSession` (forced RLS) and the cross-organization tests above are mandatory. `SqlTenantIsolationGuardTests` and `SqlPrepareSmokeIntegrationTests` must stay green with no allowlist entry; the new constants must prepare against a real server (`unnest` typed with explicit `uuid[]` casts).
- **Idempotency and batching (`chat-domain`).** The promotion statement is bounded by `LIMIT`, uses `FOR UPDATE ... SKIP LOCKED` and takes the clock as a parameter; a second pass finds nothing. Deletion of the stored object stays in the existing step 4 so the row is removed only after `IStoredObjectInspector.DeleteAsync` confirms the object is gone. The plausible wrong fix is calling S3 or the inspector from the recall transaction or deleting the `storage_object` row at recall: both can orphan or lose a blob and the host has no storage credentials in the request path. A second wrong fix is deleting the row from status 4 without the inspector.
- **`mention_count` (`chat-domain`).** Plausible wrong fix: decrementing in the purge (double-counts after any `MarkRoomRead` recompute, not idempotent). Another: `UPDATE room_member SET mention_count = 0` (wipes mentions the member has not seen). Another: blocking `FOR UPDATE` in the purge (waits behind and can deadlock with sends); the purge must use `SKIP LOCKED`.
- **Tombstones stay tombstones (158).** Do not `DELETE FROM message`, do not bump `mod_seq` in the purge, do not change victim selection, legal-hold predicates or the idempotency predicate of the two tombstone statements; the only change to them is the extra returned mention columns.
- **No new surface.** No wire packet, opcode, golden-manifest line, permission, `AuditAction`/`AuditTargetKind`, `Permissions` or `SystemRoleCatalog` edit, no `WireProtocol.Version` change, no client change, no `Startup.cs`/`Program.cs` edit, no `RetentionPolicy`/`RetentionOptions` change. `git diff origin/master -- contracts/ client/ app/ ui/ server/Nx.Domain/Identity server/Nx.Host` must be empty.
- **Architecture budgets (`review-gates`).** Never raise a number in `tests/architecture/**`; no edit there is declared. Run the architecture project; a failure means move code into a collaborator, not widen a budget.
- **Parallel work.** 168 (reactions) edits the same recall transaction and adds `0009`; 164/165 hold `0007`/`0008`; 169 and 170 touch mentions and read receipts on the client side. Before the first commit and before the final push run `git fetch origin master && git merge origin/master` (never `git rebase`); on a conflict keep BOTH sides and re-run the full Verification list. Do not implement reaction deletion in the purge (D8): record it as a follow-up in the PR description.
- **Privacy (PDP Law 91/2025).** Logs carry organization id and counts only (reuse the existing retention log methods; no file names, object keys or message text). The recall transaction still writes no body to the audit log.
- **C# 14 / Native AOT (`csharp-aot`).** PPN Systems Apache-2.0 two-line header on every new file, explicit types (no `var`), `this.` on instance members (match the local file where a file uses `_field`), no `Nx`/`Nalix`/`Avalonia` type prefixes, no reflection, no EF Core, no `System.Security.Cryptography` in `server/`, hand-written SQL only, source-generated logging only. `HashSet<(Guid, Guid)>` and `uuid[]` parameters are AOT-safe; use the existing `AddWithValue` array style of `PostgresMessageMutationStore`.
- **Naming (`feedback_project_naming`).** No type name containing `Admin` or `Core` arbitrarily; use Nalix and standard components (no custom replacement for built-ins).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A message with an attachment recalled at `T`: before `T + 1 h` a purge pass leaves its `storage_object` at `status = 4` and `FakeStoredObjectInspector.DeleteAsync` is not called; at or after `T + 1 h` one pass sets `status = 3`, `purge_attempts = 0`, `purge_next_attempt_at = now`, calls `DeleteAsync` once with the object's key, and then no row with that `id` exists in `storage_object` (`RecalledAttachment_BeforeGrace_...`, `..._AfterGrace_...`, `..._FullPass_...`).
- [ ] When `DeleteAsync` returns `false` or throws, the row stays `status = 3` with `purge_attempts = 1` and `purge_next_attempt_at = now + 2 minutes` (the existing `RetentionPurgeService.Backoff`), and a later pass retries (`RecalledAttachment_InspectorFails_...`); a second pass over a finished state changes zero rows (`RecalledAttachment_SecondPass_IsNoOp...`).
- [ ] A `Recalled` object in an organization with `organization.legal_hold = true`, or in a room with `room.legal_hold = true`, stays `status = 4` and is never passed to the inspector; an object of organization B with the same shape is not touched by organization A's pass; a row locked by another transaction is skipped and promoted on the next pass (`RecalledAttachment_LegalHold...`, `..._OtherOrganization...`, `..._RowLockedByAnotherTransaction...`).
- [ ] Downloads of the object are denied in `Recalled` and in `PendingDelete` state (`RecalledAttachment_DownloadAuthorization_IsDenied...`).
- [ ] Recall of a message that mentioned member M, who had not read it, leaves M's `room_member.mention_count` reduced by exactly one; a member who had read it, or whose `cleared_before_seq` is past it, keeps the same value; a message already excluded by an earlier `MarkRoomRead` recompute is not subtracted twice (`Recall_UnreadMentionedMember_...`, `Recall_MessageAlreadyExcludedByEarlierMarkRoomRead_DoesNotDoubleDecrement`).
- [ ] After a purge pass tombstones an expired message that mentioned an unread member, that member's `mention_count` equals `MarkRoomRead`'s recomputed value for the same state (0 when it was the only unread mention, 1 when another unread mention remains), the `message_mention` rows of the victim are gone, `TombstoneBatchResult.MessagesTombstoned` counts messages only, and a second pass changes nothing (`Purge_ExpiredMessageMentioningUnreadMember_...`, `Purge_ExpiredMessage_OtherUnreadMentionRemains_...`, `Purge_TombstoneBatch_MessagesTombstonedCountsMessagesNotMentionRows`, `Purge_SecondRun_...`). Same for cleared-history purge (`Purge_ClearedHistory_...`). A member row locked by a concurrent writer is skipped and its count equals the recompute after the next `MarkRoomRead` (`Purge_MemberRowLockedByConcurrentTransaction_...`). Organization B's identically shaped room is unchanged (`Purge_MentionRecompute_IsOrganizationScoped`).
- [ ] `SyncRooms.AllMentionCountCapped` does not count a recalled or purged `@all` message (`SyncRooms_AllMentionCountCapped_ExcludesRecalledMessage`, `..._ExcludesPurgedMessage`); no code was needed for it (D5).
- [ ] `SystemRoles_ChatMessageDeleteAny_IsHeldOnlyByOwnerAndAdministrator` passes with the Member role NOT holding the permission, a room Moderator with the Member role gets `false` from `CanRemoveOthersMessages`, the same moderator with a custom role holding `chat.message.delete_any` gets `true`, and a second `EnsureSystemRole` with different permissions keeps the stored ones; `git diff origin/master -- server/Nx.Domain/Identity` is empty.
- [ ] Exactly one new migration `server/Nx.Infrastructure/Migrations/Scripts/0012_storage_object_recalled_index.sql` exists (renumbered only on a collision at merge time); both expected lists contain it; `SqlTenantIsolationGuardTests`, `SqlPrepareSmokeIntegrationTests` and `Migration_0012_AppliedTwice_NoError_AndIndexExists` pass.
- [ ] `git diff origin/master -- contracts/ client/ app/ ui/ server/Nx.Host server/Nx.Domain/Identity` is empty (`WireProtocol.Version`, both golden manifests, `AuditAction`, `Permissions` unchanged); no number in `tests/architecture/**` changed; `Nx.Architecture.Tests` passes.
- [ ] The two skill documents state the new recall and purge behaviour, the Member-role matrix, and the "tombstones do not trigger `ON DELETE CASCADE`" warning, and no longer say "`mention_count` is not corrected" or "the physical purge is a separate sweep".
- [ ] The PR description records D1-D8 with the alternatives not built, the outcome of the "still referenced by another message" check, and the follow-ups: reactions must be deleted explicitly by the purge once 168 lands (D8, `message_reaction` is not cleaned by tombstoning), a per-organization recalled-attachment grace, and PDP erasure (165) of recalled-object rows if it needs them.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)` and zero test failures.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# Contracts are untouched, but the golden tests prove it:
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
# AOT gate for the host (server must stay trimming/AOT clean):
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64 -p:PublishAot=true
# Scope gate (all must print nothing):
git diff origin/master --name-only -- contracts client app ui server/Nx.Host server/Nx.Domain/Identity tests/architecture
```

## Out of scope

- Deleting `message_reaction` rows in the purge, and any other change for 168 (D8 is a note only); `ON DELETE CASCADE` stays as 168 defines it.
- Changing the Member system role, `SystemRoleCatalog`, `Permissions`, `RoomAuthorizer`, or back-filling permissions of existing organizations (D7); a moderator role preset or UI is a separate product decision.
- A per-organization or configurable recalled-attachment grace (`RetentionPolicy`, `RetentionOptions`, environment variables), a purge for `OmniMedia` objects, and any change to the 158 tombstone semantics (`mod_seq` stays unbumped, clients keep their cached rows).
- Server-pushing a corrected `mention_count` to clients (`SyncRooms`/`MarkRoomRead` already carry it on the next read) and any client, UI or localization change.
- Fixing a recalled object that can never be promoted because another message still references it (suspected 157 edge; reported only).
- Any change to `AuditAction`/`AuditTargetKind`, `WireProtocol.Version`, golden manifests, `Startup.cs`, `Program.cs`, `Directory.Packages.props`, `Nx.sln`, or any number in `tests/architecture/**`.
