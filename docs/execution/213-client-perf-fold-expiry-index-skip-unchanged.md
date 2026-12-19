# 213 — Client perf: allocation-free Vietnamese fold, expiry index, skip-unchanged local-store upserts

> **Type:** perf
> **Scope:** `ui/text`, `ui/storage` (local SQLite store), `ui/viewmodels` (conversation sidebar filter)
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Core/Text/VietnameseTextFolder.cs`
> - `ui/Nx.UI.ViewModels/Workspace/ConversationSidebarFilter.cs`
> - `ui/Nx.UI.Storage/LocalStore/LocalStoreSchema.cs`
> - `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs`
> - `tests/app/Nx.UI.Tests/VietnameseTextFolderTests.cs`
> - `tests/app/Nx.UI.Tests/LocalStoreMigrationTests.cs`
> - `tests/app/Nx.UI.Tests/LocalWorkspaceStoreTests.cs`
> - `tests/app/Nx.UI.Tests/LocalStoreRetentionTests.cs`
> - `tests/app/Nx.UI.Tests/LocalStoreSkipUnchangedWriteTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ClientPerformanceStructureTests.cs`

## Context

An audit of the Avalonia client hot paths (conversation list refresh, unaccented search, SQLite local store, collection updates) found three concrete wins; everything else audited is already batched or reset-based (see Findings). The wins: (1) every sidebar refresh and every search keystroke re-folds the query once per room per field and allocates a `StringBuilder` plus two strings even for plain ASCII; (2) the periodic and on-open expiry purge scans the whole `messages` table because no index covers `expires_at_unix_ms`; (3) every room-list sync and every overlapping message sync rewrites rows whose content did not change (`INSERT OR REPLACE` / `ON CONFLICT ... WHERE excluded.mod_seq >=`), dirtying WAL pages for nothing. Each change is locked by a behaviour test and a structural architecture test that fails if the old shape returns. Rules: avalonia-client skill, `csharp-aot` (hand-written SQL, no reflection). No `WorkspaceViewModel` / `SocketWorkspaceSession` file is edited or added, and no line-count pin is added or relied on.

## Findings

- Verified: `VietnameseTextFolder.Fold` always calls `Normalize(FormD)`, allocates a `StringBuilder`, then `ToString().Trim()` — no ASCII fast path — `ui/Nx.UI.Core/Text/VietnameseTextFolder.cs:26-48`.
- Verified: `ContainsFolded` folds the needle on every call, so a filter over N rooms folds the same query 2N times (title + preview) — `ui/Nx.UI.Core/Text/VietnameseTextFolder.cs:55-70`, called per room at `ui/Nx.UI.ViewModels/Workspace/ConversationSidebarFilter.cs:94-95`; `FilterRooms` runs on every `SearchQuery` change and every push via `RefreshConversationList` — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs:101-105,134-150`.
- Verified: the purge selects `WHERE expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now LIMIT $limit` (`ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs:755`), run on open (`:201`) and every 15 minutes after a write (`:762-779`); the only message index is `ix_messages_room_seq(room_id, room_seq)` and `messages` is `WITHOUT ROWID` with the JSON payload inline — `ui/Nx.UI.Storage/LocalStore/LocalStoreSchema.cs:12-13` (a full scan reads every payload).
- Verified: `UpsertRoomsCoreAsync` uses `INSERT OR REPLACE INTO rooms` for every room on every sync (`SqliteLocalWorkspaceStore.cs:796-811`), called with the whole list by `ReplaceRoomsAsync` (`:354-388`) from `RoomSyncSessionService.LoadRoomsAsync` (`app/Nx.Shell/Services/RoomSyncSessionService.cs:54`); `UpsertMessagesCoreAsync` updates when `excluded.mod_seq >= messages.mod_seq`, so an equal-`mod_seq` re-delivery rewrites the row (`SqliteLocalWorkspaceStore.cs:815-823`).
- Verified already optimal (do not touch): bulk writes already run in one transaction with a reused parameterised command (`SqliteLocalWorkspaceStore.cs:354-388,447-458,531-563,796-842`); collections are replaced by one Reset (`ui/Nx.UI.ViewModels/Collections/ObservableRangeList.cs:20-34`); `RefreshConversationList` updates in place when the room sequence is unchanged (`WorkspaceViewModel.Sidebar.cs:169-202`); the `UIThread.Post` sites are per-view, not per-item.
- Verified: `Nx.UI.ViewModels` has no `InternalsVisibleTo` for tests, so the `internal` `ConversationSidebarFilter` is covered by a file-based architecture test (same technique as `SettingsAndContactsViewModelStructureTests.ContactsFriendsSearch_StaysFoldedInOneProjection`); `Nx.UI.Storage` exposes internals to `Nx.UI.Tests` (`ui/Nx.UI.Storage/Nx.UI.Storage.csproj:9`).
- Verified: existing tests pinning schema version 1 that must follow the bump: `tests/app/Nx.UI.Tests/LocalStoreMigrationTests.cs` (`Assert.Equal(1, LocalStoreSchema.CurrentVersion)` ~line 60, `Assert.Equal(1L, ... user_version)` in the at-current-version test ~line 84, `Assert.Equal(1, ex.SupportedVersion)` in the two typed-exception tests) and `tests/app/Nx.UI.Tests/LocalWorkspaceStoreTests.cs:81`.
- Suspected: `Migrator_FailingStep_RollsBackSchemaAndVersion` (builds its own `steps` from `Steps[0]`, asserts version 1) needs no change; confirm by running it.

## Tasks

1. **Fold fast path.** In `VietnameseTextFolder.Fold` add, after the blank check: if every char is `< 0x80`, then (a) when the text has no `A-Z`, no `-`, no `_`, and no leading/trailing whitespace, return the same string instance (zero allocation); (b) otherwise build the result with `string.Create` (lowercase ASCII, `-`/`_` to space) and `Trim()` it. Non-ASCII input keeps the existing `Normalize(FormD)` path unchanged. Add `public static bool ContainsPrefolded(string? haystack, string foldedNeedle)` = `foldedNeedle.Length == 0 || (!string.IsNullOrWhiteSpace(haystack) && Fold(haystack).Contains(foldedNeedle, StringComparison.Ordinal))`; make `ContainsFolded` call `Fold(needle)` once then delegate to it. Results of `Fold`/`ContainsFolded` must be identical for all inputs.
2. **Hoist the query fold.** In `ConversationSidebarFilter.FilterRooms` compute `string foldedQuery = VietnameseTextFolder.Fold(searchQuery);` once before the loop and replace the two `ContainsFolded(..., searchQuery)` calls with `ContainsPrefolded(..., foldedQuery)`. A blank query still matches every room.
3. **Expiry index (forward schema step).** In `LocalStoreSchema.cs` add `public const string V2 = "CREATE INDEX ix_messages_expiry ON messages(expires_at_unix_ms) WHERE expires_at_unix_ms > 0;"`, append it to `Steps`, set `CurrentVersion = 2`. Never edit `V1`. In `SqliteLocalWorkspaceStore.cs` lift the purge select into `internal const string ExpiredIdsSql = "SELECT message_id FROM messages WHERE expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now LIMIT $limit"` and use it as `"INSERT INTO purge_ids " + ExpiredIdsSql`; same semantics.
4. **Skip unchanged rows.** In `UpsertRoomsCoreAsync` replace `INSERT OR REPLACE INTO rooms(...)` with `INSERT INTO rooms(room_id, sort_key, payload) VALUES(...) ON CONFLICT(room_id) DO UPDATE SET sort_key = excluded.sort_key, payload = excluded.payload WHERE rooms.sort_key <> excluded.sort_key OR rooms.payload <> excluded.payload`. In `UpsertMessagesCoreAsync` extend the existing `WHERE excluded.mod_seq >= messages.mod_seq` with `AND (excluded.payload <> messages.payload OR excluded.mod_seq <> messages.mod_seq OR excluded.room_seq <> messages.room_seq OR excluded.expires_at_unix_ms <> messages.expires_at_unix_ms OR excluded.room_id <> messages.room_id)`. Keep the single transaction and reused parameters.
5. **Tests (never skip or weaken).**
   - `VietnameseTextFolderTests`: `Fold_AsciiAlreadyFolded_ReturnsSameInstanceWithoutAllocating` (`Assert.Same`; after a warm-up call, `GC.GetAllocatedBytesForCurrentThread()` delta == 0 over 1000 calls of `Fold("nguyen van a")` and `ContainsPrefolded("nguyen van a", "van")`); `Fold_AsciiMixedCaseAndSeparators_MatchesLegacyResult` (theory: `"  Hello-World_X "` -> `"hello world x"`, `"ABC"` -> `"abc"`, `"a-b"` -> `"a b"`, `"x"`, `"   "` -> `""`, `""`, `null` -> `""`, `"Nguyễn Văn Đạt"` -> `"nguyen van dat"`, `"kỹ-thuật"` -> `"ky thuat"`); `ContainsPrefolded_EqualsContainsFolded_ForMixedInputs`.
   - `LocalStoreMigrationTests`: change the literal-`1` schema assertions listed in Findings to `LocalStoreSchema.CurrentVersion`; add `Migrator_V1Database_MigratesToV2_CreatesExpiryIndexAndKeepsRows` (migrate a raw DB with `[LocalStoreSchema.V1]`, insert a room and a message, then migrate with `LocalStoreSchema.Steps`; assert `user_version == 2`, `sqlite_master` has `ix_messages_expiry`, rows preserved) and `Schema_StepsCountEqualsCurrentVersion`. `LocalWorkspaceStoreTests.cs:81`: expect `LocalStoreSchema.CurrentVersion`.
   - `LocalStoreRetentionTests.PurgeSelect_UsesExpiryIndexInsteadOfTableScan`: open a store, raw connection runs `EXPLAIN QUERY PLAN ` + `SqliteLocalWorkspaceStore.ExpiredIdsSql` with `$now`/`$limit` bound; assert a detail row contains `ix_messages_expiry` and none contains `SCAN messages`.
   - `LocalStoreSkipUnchangedWriteTests` (new): on a fresh DB, a raw connection creates `CREATE TABLE write_log(t TEXT)` and `AFTER INSERT` / `AFTER UPDATE` triggers on `rooms` and `messages` inserting `'rooms'`/`'messages'` into `write_log`; then (a) `ReplaceRoomsAsync` twice with identical rooms -> second call adds 0 log rows; changing one room's `Title` -> exactly 1; (b) `UpsertMessagesAsync` twice with the same `StoredMessage` -> second adds 0; edited body with higher `ModSeq` -> 1; lower `ModSeq` still ignored -> 0.
   - `ClientPerformanceStructureTests` (new, file-based via `RepositoryLayout.Root`): `ConversationSidebarFilter_FoldsQueryOnce` (contains `VietnameseTextFolder.Fold(searchQuery)` and `ContainsPrefolded(`, does not contain `ContainsFolded(`); `LocalStoreSchema_DeclaresExpiryIndexAsForwardStep` (contains `ix_messages_expiry` and `V2`; the `V1` literal block does not contain `ix_messages_expiry`); `LocalStore_RoomAndMessageUpserts_SkipUnchangedRows` (store source contains `ON CONFLICT(room_id) DO UPDATE`, `WHERE rooms.sort_key <> excluded.sort_key`, `excluded.payload <> messages.payload`, and not `INSERT OR REPLACE INTO rooms`). No line counts.

## Constraints

- Skills: `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`. Explicit types (no `var`), `this.` on instance members, 2-line PPN Systems header on new files, no `Nx` type prefixes, hand-written SQL only, no reflection.
- Plausible wrong fixes: editing `V1` instead of appending `V2` (breaks existing user databases; forward-only); a static fold cache (unbounded growth, keeps message text in memory); changing `>=` to `>` on `mod_seq` (breaks equal-`mod_seq` edits and existing characterization tests).
- Sign-out must not delete local data; this prompt adds an index and deletes nothing. Do not change purge cadence.
- Do not edit or add any `WorkspaceViewModel*` or `SocketWorkspaceSession*` file. Do not add line-count pins.
- Executors have no Docker; all tests use in-process SQLite only.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `Fold("nguyen van a")` returns the same instance and allocates 0 bytes per call; `Fold("  Hello-World_X ")` == `"hello world x"`; `Fold("Nguyễn Văn Đạt")` == `"nguyen van dat"`.
- [ ] `ConversationSidebarFilter.cs` has one `VietnameseTextFolder.Fold(searchQuery)` and no `ContainsFolded(` (`ClientPerformanceStructureTests.ConversationSidebarFilter_FoldsQueryOnce`).
- [ ] `LocalStoreSchema.CurrentVersion == 2 == Steps.Count`; a V1 database opens, gains `ix_messages_expiry`, keeps its rows; `EXPLAIN QUERY PLAN` of `ExpiredIdsSql` mentions `ix_messages_expiry` and not `SCAN messages`.
- [ ] Identical `ReplaceRoomsAsync` / `UpsertMessagesAsync` repeats write 0 rows (trigger log); a changed room or higher-`ModSeq` message writes exactly 1.
- [ ] Existing local-store tests (`LocalWorkspaceStoreTests`, `LocalStoreRetentionTests`, `LocalStoreMigrationTests`, `LocalStoreWorkerTests`, `LocalStoreEncryptionTests`) pass unmodified apart from the version-literal updates in Findings.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Core/Nx.UI.Core.csproj -c Release
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `TimelineEntryProjector.cs`, `AvatarBytesHydrator.cs`, `WorkspaceViewModel*.cs`, `SocketWorkspaceSession*.cs`, `RoomListPushService.cs` and other files owned by open PRs.
- Socket packet decoding, image/avatar caching, dispatcher posting, `DeleteRoomRowsAsync` command reuse (audited: no measurable win, or in-flight files).
- Any wire contract, server, or `WireProtocol.Version` change; any change to `V1` DDL; purge cadence or retention semantics.
