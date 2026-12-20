# 233 — Make the local store's member and label replaces diff-based (skip unchanged rows) instead of delete-all-and-reinsert

> **Coordinator decisions (binding):**
> - Dev phase: no wire, contract, server or migration change; `WireProtocol.Version` stays 1; the SQLite schema (`LocalStoreSchema`) is NOT changed (no new `Steps` entry), only the statements the store runs.
> - Logout must not delete local data: nothing here touches sign-out, `DisposeAsync`, or any file deletion; the `workspace.db` file stays across sign-out (`SocketWorkspaceSession.cs:290-297`).
> - Owner decision: no line-count pin, cap or budget in any test; lock the design with structural tests and behaviour tests only.
> - Do not touch any in-flight path (`inflight.txt`). In particular do not edit `ILocalWorkspaceStore.cs`, `SessionTestDoubles.cs`, `Nx.UI.Tests.csproj` or `Nx.Architecture.Tests.csproj`; no interface member is added or changed by this prompt.
> - Never write "Org" for Organization; no `Nx` prefix on new C# type names.

> **Type:** perf
> **Scope:** `ui/storage` (SQLite local workspace store) + client-side behaviour and architecture tests
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs`
> - `tests/app/Nx.UI.Tests/LocalStoreSkipUnchangedMembersLabelsTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/LocalStoreReplaceStructureTests.cs` (new)
>
> Not declared, do not edit: `ILocalWorkspaceStore.cs`, `InMemoryLocalWorkspaceStore.cs`, `LocalStoreSchema.cs`, `LocalStoreMigrator.cs`, every file under `app/`, `client/`, `server/`, `contracts/`, `wasm/`, every existing test file (including `LocalStoreSkipUnchangedWriteTests.cs`, `LocalWorkspaceStoreTests.cs`, `ClientPerformanceStructureTests.cs`), every `.csproj`.

## Context

Audit of the client local store and sync path (`ui/Nx.UI.Storage`, `app/Nx.Shell/Services/RoomSyncSessionService.cs`, `SocketWorkspaceSession.LocalCache.cs`): the store is already well batched. Rooms, messages and labels of a page are written in one transaction on one dedicated worker thread, room and message upserts already skip unchanged rows (prompt 213), and there is no N+1 read per room or message. What is left is two replace operations that still rewrite every row on every call: `ReplaceMembersAsync` runs on every room open (`RoomSyncSessionService.LoadMembersAsync`), and `ReplaceLabelsAsync` runs on every label load. Both `DELETE` the whole set and re-`INSERT OR REPLACE` it, so an unchanged member list of N people costs N+1 row writes (plus WAL growth and index churn) when it should cost zero. This prompt applies to members and labels the same skip-unchanged pattern the rooms and messages already use (`ON CONFLICT ... DO UPDATE ... WHERE <changed>`) plus a targeted delete of rows that disappeared. Public behaviour (what `LoadMembersAsync` / `LoadLabelsAsync` return, ordering, avatar-byte stripping) is unchanged. Rules: `csharp-aot`, `avalonia-client`, `testing`, `do-not-do`, `review-gates`.

## Findings

- Verified: `ReplaceMembersAsync` opens a transaction, runs `DELETE FROM members WHERE room_id = $room`, then `INSERT OR REPLACE INTO members(room_id, member_id, ordinal, payload)` for every member — `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs:534-564`. `ReplaceLabelsAsync` does the same with `DELETE FROM labels` and `INSERT OR REPLACE INTO labels(label_id, ordinal, payload)` — `SqliteLocalWorkspaceStore.cs:590-617`.
- Verified: callers replace unconditionally after every successful fetch: members on every call of `RoomSyncSessionService.LoadMembersAsync` — `app/Nx.Shell/Services/RoomSyncSessionService.cs:116-143` (replace at `:137`); labels in `ConversationLabelSessionService` — `app/Nx.Shell/Services/ConversationLabelSessionService.cs:31`.
- Verified: the skip-unchanged pattern already exists for rooms and messages: `ON CONFLICT(room_id) DO UPDATE ... WHERE rooms.sort_key <> excluded.sort_key OR rooms.payload <> excluded.payload` — `SqliteLocalWorkspaceStore.cs:799-818`; messages — `:820-852`. `ReplaceRoomsAsync` already computes "existing ids not in keep" and deletes only those — `:357-392`. The existing trigger-based write counter test is `tests/app/Nx.UI.Tests/LocalStoreSkipUnchangedWriteTests.cs:35-59,86-101` (AFTER INSERT/UPDATE triggers writing to a `write_log` table, `LogCount()` reads it through a second read-only connection).
- Verified: schema keys — `members` PRIMARY KEY `(room_id, member_id)`, `labels` PRIMARY KEY `label_id`, both with an `ordinal` and a `payload` column — `ui/Nx.UI.Storage/LocalStore/LocalStoreSchema.cs:12-15`. The `ordinal` carries list order and must be part of the change test (a pure reorder must still write).
- Verified: member payloads are serialised with `AvatarBytes = null` (`SqliteLocalWorkspaceStore.cs:559`), label payloads as is (`:613`); the in-memory store keeps the same semantics and is not affected (`InMemoryLocalWorkspaceStore.cs:174-183,195-`).
- Verified: existing behaviour tests that must stay green unmodified: `LocalWorkspaceStoreTests` (members round trip at `:127-128,217-229`, cascade at `:415-429`), `LocalStoreWorkerTests`, `LocalStoreSkipUnchangedWriteTests`.
- Verified: the test project uses default globbing (no `<Compile Include>`), so a new test file needs no `.csproj` edit — `tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj` has only package and project references.
- Suspected (do not act on it): the live push path `SocketWorkspaceSession.LocalCache.cs:63-84` (upsert transaction, `GetHighestModSeqAsync`, then an autocommit `SetHighestModSeqAsync` per pushed message) and `RoomSyncSessionService.LoadMessagesAsync` (`:66-113`: cursor read, upsert, cursor write, reload) could be merged into one transaction with a new store method, but that needs a new `ILocalWorkspaceStore` member (touches the in-flight `SessionTestDoubles.cs` fake) and must keep `SocketWorkspacePushCursorTests` semantics; separate prompt after the in-flight PR merges.

## Tasks

1. **`ReplaceMembersAsync`** in `SqliteLocalWorkspaceStore.cs` (keep signature, `RunAsync`, transaction and `await using` shape): inside the transaction
   - read the room's existing ids with `SELECT member_id FROM members WHERE room_id = $room` into a `HashSet<string>`; build a `HashSet<string>` `keep` of `Id(item.MemberId)` for the incoming list;
   - delete only the rows no longer present: `DELETE FROM members WHERE room_id = $room AND member_id = $member` once per existing id not in `keep` (reuse one command with parameters, like `DeleteRoomRowsAsync`);
   - upsert every incoming member with `INSERT INTO members(room_id, member_id, ordinal, payload) VALUES($room, $member, $ordinal, $payload) ON CONFLICT(room_id, member_id) DO UPDATE SET ordinal = excluded.ordinal, payload = excluded.payload WHERE members.ordinal <> excluded.ordinal OR members.payload <> excluded.payload`; same parameters, same `AvatarBytes = null` serialisation as today.
   - The final table content for the room must be identical to the old delete-all-then-insert result for every input, including an empty list (all rows deleted) and duplicate member ids (last occurrence wins, as `INSERT OR REPLACE` did).
2. **`ReplaceLabelsAsync`**: same shape. `SELECT label_id FROM labels`, delete only absent ids (`DELETE FROM labels WHERE label_id = $label`), upsert with `ON CONFLICT(label_id) DO UPDATE SET ordinal = excluded.ordinal, payload = excluded.payload WHERE labels.ordinal <> excluded.ordinal OR labels.payload <> excluded.payload`.
3. Remove the literal text `INSERT OR REPLACE INTO members`, `INSERT OR REPLACE INTO labels`, `DELETE FROM members WHERE room_id = $room"` (the unconditional whole-room delete inside `ReplaceMembersAsync`) and `"DELETE FROM labels"` from those two methods. Do NOT remove `DeleteRoomRowsAsync`'s `DELETE FROM {table} WHERE room_id = $room` loop (`:854-862`), `ReplaceRoomMessagesAsync`'s message delete (`:470-476`), or anything in `RemoveRoomAsync`/`ReplaceRoomsAsync`.
4. **Behaviour tests** — new `tests/app/Nx.UI.Tests/LocalStoreSkipUnchangedMembersLabelsTests.cs` (`LocalStoreSkipUnchangedMembersLabelsTests`, `[Collection("Headless")]`, `IAsyncLifetime`, same temp-dir + `SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, DbPath)` setup and `ClearAllPools()` cleanup as `LocalStoreSkipUnchangedWriteTests`; copy its small `Exec`/`LogCount` helpers locally, do not edit that file). In `InitializeAsync` create `write_log(t TEXT)` and AFTER INSERT, AFTER UPDATE **and AFTER DELETE** triggers for tables `members` and `labels` (each inserts the table name into `write_log`). The old code makes every assertion below with "writes nothing" fail, because it deletes and re-inserts all rows:
   - `ReplaceMembers_IdenticalRepeat_WritesNothing`: replace a 3-member list, record `baseline = LogCount()` (assert it equals 3), replace an equal list built fresh (`with` copies, same order) and assert `LogCount() == baseline`.
   - `ReplaceMembers_OneMemberChanged_WritesExactlyOneRow`: change one member's `DisplayName`; assert `LogCount() == baseline + 1`; `LoadMembersAsync` returns the new name, other two unchanged.
   - `ReplaceMembers_Reordered_WritesOnlyMovedRowsAndLoadsInNewOrder`: swap members 0 and 1 of 3; assert `LogCount() == baseline + 2` and the loaded order is `[b, a, c]` (ordinal is part of the change test).
   - `ReplaceMembers_RemovedMember_DeletesOnlyThatRow`: replace `[a,b,c]` with `[a,b]` (survivors keep their ordinals) and assert `LogCount() == baseline + 1`, loaded list is `[a,b]`.
   - `ReplaceMembers_EmptyList_ClearsRoom_AndOtherRoomUntouched`: two rooms seeded; replace room 1 with `[]`; room 1 loads empty, room 2 still returns its member, and `LogCount()` grew only by room 1's row count.
   - `ReplaceMembers_StripsAvatarBytes_AndRoundTripsFields`: member with `AvatarBytes = [1,2,3]`, `Role`, `RoleLabel`, `IsOnline`, `AvatarColorIndex`, `AvatarObjectId` set; after replace and reload every field equals the input except `AvatarBytes == null`.
   - `ReplaceLabels_IdenticalRepeat_WritesNothing`, `ReplaceLabels_OneChanged_WritesExactlyOneRow`, `ReplaceLabels_RemovedLabel_DeletesOnlyThatRow`, `ReplaceLabels_Reordered_WritesOnlyMovedRowsAndLoadsInNewOrder` with the same shape over `ConversationLabelItem` (read `ui/Nx.UI.Core/Models/ConversationLabelItem.cs` for its required members before constructing one).
5. **Architecture tests** — new `tests/architecture/Nx.Architecture.Tests/LocalStoreReplaceStructureTests.cs` (`LocalStoreReplaceStructureTests`, file-based like `ClientPerformanceStructureTests`: `File.ReadAllText(Path.Combine(RepositoryLayout.Root, "ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs"))`; add a private `Body(source, startMarker)` that slices from `public Task ReplaceMembersAsync(` (resp. `public Task ReplaceLabelsAsync(`) to the next `/// <inheritdoc />`):
   - `ReplaceMembersAsync_UpsertsOnlyChangedRows`: body contains `ON CONFLICT(room_id, member_id) DO UPDATE` and `members.payload <> excluded.payload` and `members.ordinal <> excluded.ordinal`; contains neither `INSERT OR REPLACE` nor `DELETE FROM members WHERE room_id = $room"`.
   - `ReplaceLabelsAsync_UpsertsOnlyChangedRows`: body contains `ON CONFLICT(label_id) DO UPDATE` and `labels.payload <> excluded.payload` and `labels.ordinal <> excluded.ordinal`; contains neither `INSERT OR REPLACE` nor `DELETE FROM labels"`.
   - `LocalStore_NeverUsesInsertOrReplaceForReplicatedLists`: the whole store source contains no `INSERT OR REPLACE INTO rooms`, `INSERT OR REPLACE INTO members` or `INSERT OR REPLACE INTO labels`.
   - `LocalStoreSchema_IsUnchangedByThisPass`: `LocalStoreSchema.cs` still declares `CurrentVersion = 2` (guards against a schema change sneaking in; update the number only in a prompt that adds a `Steps` entry).
6. Run the Verification commands. A compile error in a file outside Declared paths is a blocker issue, not an ad-hoc edit.

## Constraints

- `avalonia-client`, `csharp-aot`: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members, `ConfigureAwait(false)` inside the store (worker thread, no `SynchronizationContext`) and `ConfigureAwait(true)` in tests as the neighbouring tests do, hand-written SQL only (no ORM), AOT-safe `LocalStoreJsonContext` serialisation unchanged.
- Keep all work on the existing single SQLite worker (`RunAsync`); do not add a second connection, a lock, a cache of the last-written list, or any new field on the store. Dropping the whole-list rewrite must not be replaced with an in-memory "same as last time" shortcut: the database is the authority (another process or a restored file may differ).
- Wrong fix 1: comparing in C# by loading the old list and skipping `ReplaceMembersAsync` entirely when equal. That still issues a read per call and misses partial changes; the SQL-level `WHERE changed` is the established pattern (`:799-818`).
- Wrong fix 2: leaving `ordinal` out of the `WHERE`. A reorder would then silently keep the old order on reload.
- Wrong fix 3: changing `ILocalWorkspaceStore` or the in-memory store, or editing `LocalStoreSkipUnchangedWriteTests`. Add new test files only.
- Logout must not delete local data: this prompt adds no delete path beyond removing rows that the server's authoritative list no longer contains, exactly as the old replace did.
- No line-count pin or cap in any test (owner decision).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Replacing an identical 3-member list a second time adds `0` rows to `write_log` (`LocalStoreSkipUnchangedMembersLabelsTests.ReplaceMembers_IdenticalRepeat_WritesNothing`), and the same for labels (`ReplaceLabels_IdenticalRepeat_WritesNothing`). Against the old delete-and-reinsert code these fail (it logs `3` deletes plus `3` inserts).
- [ ] Changing one member or label writes exactly `1` row; swapping two of three writes exactly `2` and reloads in the new order; removing the last of three deletes exactly `1` row (tests named in Task 4 pass).
- [ ] `ReplaceMembers_StripsAvatarBytes_AndRoundTripsFields` passes: all fields round-trip, `AvatarBytes` is `null`.
- [ ] `LocalStoreReplaceStructureTests.ReplaceMembersAsync_UpsertsOnlyChangedRows`, `ReplaceLabelsAsync_UpsertsOnlyChangedRows`, `LocalStore_NeverUsesInsertOrReplaceForReplicatedLists` and `LocalStoreSchema_IsUnchangedByThisPass` pass.
- [ ] `LocalWorkspaceStoreTests`, `LocalStoreWorkerTests`, `LocalStoreSkipUnchangedWriteTests`, `LocalStoreMigrationTests`, `LocalStoreEncryptionTests`, `LocalStoreRetentionTests` and `ClientPerformanceStructureTests` pass unmodified.
- [ ] `git diff --stat` shows only the three declared paths; no `ILocalWorkspaceStore`, in-memory store, schema, `.csproj` or wire file changed; `WireProtocol.Version` stays 1.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~LocalStore|FullyQualifiedName~LocalWorkspaceStore"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Merging the sync/push cursor write into the message upsert transaction and any new `ILocalWorkspaceStore` member (needs the in-flight session test fake; separate prompt, see the suspected finding).
- `ReplaceRoomMessagesAsync` (delete-then-insert on the `HasMore` newest-page path; legitimately authoritative), room-list replace, drafts, saved attachments.
- Any schema/index change, `PRAGMA` tuning, media disk cache, in-memory store, wire contract, server, UI or ViewModel change.
