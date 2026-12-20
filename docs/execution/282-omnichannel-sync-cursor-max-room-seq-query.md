# 282 — Read the highest cached room_seq with one scalar query instead of loading 200 messages in the omnichannel delta sync

> **Type:** perf
> **Scope:** `app/shell` + `ui/storage` (local store port, SQLite and in-memory implementations)
> **Depends on:** none (prompt 279 / PR #370, which introduced `ConversationSyncCursor`, is already on `origin/master`)
> **Declared paths:**
> - `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs`
> - `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs`
> - `ui/Nx.UI.Storage/LocalStore/InMemoryLocalWorkspaceStore.cs`
> - `app/Nx.Shell/Services/ConversationSyncCursor.cs`
> - `app/Nx.Shell/Services/OmnichannelRoomSessionService.cs`
> - `tests/app/Nx.UI.Tests/LocalWorkspaceStoreTests.cs`
> - `tests/app/Nx.UI.Tests/Session/ConversationSyncCursorTests.cs`
> - `tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs`
> - `tests/app/Nx.UI.Tests/SocketWorkspacePushCursorTests.cs`
> - `tests/app/Nx.UI.Tests/SocketWorkspaceOmnichannelTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ClientSyncHotPathStructureTests.cs`

## Context

Opening an omnichannel conversation runs `OmnichannelRoomSessionService.LoadMessagesAsync`, which first loads up to 200 cached messages (SQLite read plus one `JsonSerializer.Deserialize` per row) only so that `ConversationSyncCursor.Start` can scan them for the highest `RoomSeq`. The same method then loads the same 200 messages again at the end to return them, so the first load is pure waste. The local store already has the index needed to answer "highest cached `room_seq` of a room" in O(log n), so one new scalar member on `ILocalWorkspaceStore` removes a 200-row read and 200 JSON deserializations from every conversation open. Behaviour must stay identical, including the empty-cache fallback. Local data is never deleted by this change (logout keeps the database, `LocalStoreCursorTransactionStructureTests.StoreClasses_NeverDeleteTheDatabase_SoLogoutKeepsLocalData` stays green).

## Findings

- Verified: the only caller that loads messages purely to read a max sequence is the omnichannel sync. `OmnichannelRoomSessionService.cs:91` loads `CachedMessageLimit` (200, `RoomSyncSessionService.cs:31`) messages and passes them to `ConversationSyncCursor.Start(cached, room.LastSeq, ...)` at `:93`; `cached` is used for nothing else. The final `store.LoadMessagesAsync` at `:132` (and the catch at `:136`) must stay: they return the list to the caller.
- Verified: the other `store.LoadMessagesAsync` call sites do not read a max seq. `ChatReactionSessionService.cs:35` and `ChannelReactionSessionService.cs:43` look up one message by id; `RoomSyncSessionService.cs:74,91,95` return the list and its delta cursor is the mod-seq (`GetHighestModSeqAsync`, `:67`); `SocketWorkspaceSession.LocalCache.cs:27` returns the list. Nothing else to fold in.
- Verified: `ConversationSyncCursor.Start` returns `Math.Max(0, roomLastSeq - pageLimit)` when `cached.Count == 0`, otherwise the max of `RoomSeq` starting from 0 (`ConversationSyncCursor.cs:13-31`). Cached rows that are all `RoomSeq == 0` return 0 without fallback (test `ConversationSyncCursorTests.Start_AllZeroCachedSequences_StartsAtZeroWithoutFallback`). A plain `long` return from the store cannot tell "no rows" from "max is 0", so the new port member must return `long?` (`null` = no non-expired cached row).
- Verified: `SqliteLocalWorkspaceStore.LoadMessagesAsync` (`SqliteLocalWorkspaceStore.cs:419-445`) filters `room_id = $room AND NOT (expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now)` and orders by `room_seq DESC LIMIT $limit`. The in-memory store applies the same expiry filter and orders by `Message.RoomSeq` (`InMemoryLocalWorkspaceStore.cs:111-129`). The column `room_seq` is written from `item.RoomSeq` (`SqliteLocalWorkspaceStore.cs:~1006`, `seq.Value = item.RoomSeq`), so column and payload agree. The new query must apply the same expiry predicate or an expired top row would change the cursor.
- Verified: the SQLite schema already has the covering index `CREATE INDEX ix_messages_room_seq ON messages(room_id, room_seq)` (`ui/Nx.UI.Storage/LocalStore/LocalStoreSchema.cs:16`), and `CurrentVersion = 2` is locked by `LocalStoreCursorTransactionStructureTests.LocalStoreSchema_StillVersion2`. No index and no schema migration is needed; do NOT touch `LocalStoreSchema.cs`. The store is one database per account scope (`ScopeKey`), so there is no `organization_id`/account column to add to the predicate; the scope is the database file.
- Verified: `ILocalWorkspaceStore` has no member-count cap (no architecture test counts its methods; the `GetMethods().Length` caps in `ChatPersistenceStructureTests.cs:77` and siblings target server persistence ports). The only structural rule is `LocalStoreCursorTransactionStructureTests.ILocalWorkspaceStore_HasNoMemberWithABody` (`:114-121`), which forbids default interface members. So add one abstract member to the existing port; no separate port is needed.
- Verified: hand-written implementers that must gain the member (a missing one is a compile error, which is the intended lock): `SqliteLocalWorkspaceStore`, `InMemoryLocalWorkspaceStore`, `LoggedWorkspaceStore` (`tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs:300`) and `NotifyingStore` (`tests/app/Nx.UI.Tests/SocketWorkspacePushCursorTests.cs:193`). `Substitute.For<ILocalWorkspaceStore>()` users (`RoomCacheEvictionTests.cs:106`, `ChatReactionSessionServiceTests.cs:109`) need no change.
- Suspected (confirm while implementing): SQLite's built-in `MAX()` optimisation does not apply when a non-index predicate (the expiry filter) is present, so use `SELECT room_seq ... ORDER BY room_seq DESC LIMIT 1` through `ix_messages_room_seq` (stops at the first non-expired row) rather than `SELECT MAX(room_seq)`. Both give identical results; the ordered form keeps the access path O(log n + skipped expired rows).

## Tasks

1. `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs`: directly after `LoadMessagesAsync` add the abstract member (no body, no default implementation):
   `/// <summary>Gets the highest <c>room_seq</c> among the non-expired cached messages of a room (same expiry rule as <see cref="LoadMessagesAsync"/>), or <see langword="null"/> when the room has none.</summary>`
   `Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default);`
2. `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs`: add `public Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default)` with `/// <inheritdoc />`, placed after `LoadMessagesAsync`, following the `GetHighestModSeqAsync` shape (`:566-575`): `this.RunAsync<long?>(async workerCt => ...)` with `this.Command("SELECT room_seq FROM messages WHERE room_id = $room AND NOT (expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now) ORDER BY room_seq DESC LIMIT 1")`, parameters `$room` = `Id(roomId)` and `$now` = `this._time.GetUtcNow().ToUnixTimeMilliseconds()`, `ExecuteScalarAsync`, return `value is long l ? l : null`. It must not select or deserialize `payload`.
3. `ui/Nx.UI.Storage/LocalStore/InMemoryLocalWorkspaceStore.cs`: add the same member under `lock (_lock)` using the same expiry filter as `LoadMessagesAsync` (`!(m.ExpiresAtUnixMs > 0 && m.ExpiresAtUnixMs <= now)`); an unknown room or no non-expired row returns `null`; otherwise the maximum `m.Message.RoomSeq` (no sorting, no allocation of a list; a simple loop).
4. `app/Nx.Shell/Services/ConversationSyncCursor.cs`: change `Start` to `internal static long Start(long? highestCachedSeq, long roomLastSeq, int pageLimit)`: `highestCachedSeq is null` returns `Math.Max(0, roomLastSeq - pageLimit)`; otherwise `Math.Max(0, highestCachedSeq.Value)` (the old loop started at 0, so a negative value must still yield 0). Remove the `System.Collections.Generic` and `Nx.UI.Core.Models` usings if they become unused. The file must stay pure: it may not mention `async `, `await `, `ISocketSession`, `ILocalWorkspaceStore`, `TimeProvider` or `Task` (existing test `ClientSyncHotPathStructureTests.ConversationSyncCursor_IsPureAndOwnsTheRule`).
5. `app/Nx.Shell/Services/OmnichannelRoomSessionService.cs` (`LoadMessagesAsync`, `:87-138`): replace the line-91 `store.LoadMessagesAsync(...)` and the `cached` variable with `long? highestCached = await store.GetHighestRoomSeqAsync(roomId, ct).ConfigureAwait(false);` and call `ConversationSyncCursor.Start(highestCached, room.LastSeq, RoomSyncSessionService.CachedMessageLimit)`. Keep `ConversationRoomItem room = channelRooms[roomId];` where it is relative to the try/catch (a missing room still falls into the catch exactly as today). Leave the final return at `:132` and the catch return at `:136` unchanged.
6. Test doubles: add `public Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default) => _inner.GetHighestRoomSeqAsync(roomId, ct);` to `LoggedWorkspaceStore` (`SessionTestDoubles.cs`) and `this.Inner.GetHighestRoomSeqAsync(roomId, ct)` to `NotifyingStore` (`SocketWorkspacePushCursorTests.cs`). In `LoggedWorkspaceStore` also add two counters `public int LoadMessagesCalls { get; private set; }` (incremented inside its existing `LoadMessagesAsync` forwarder) and `public int HighestRoomSeqCalls { get; private set; }` (incremented in the new forwarder), so a behaviour test can count store reads.
7. `tests/app/Nx.UI.Tests/LocalWorkspaceStoreTests.cs` (decision table, run for BOTH `SqliteLocalWorkspaceStore` via `OpenStoreAsync(time)` and `InMemoryLocalWorkspaceStore` via `NewMemoryStore()`, using a `FakeTimeProvider` and `StoredMessage` rows with `ExpiresAtUnixMs`, following the retention tests in `LocalStoreRetentionTests.cs`; write the cases as one `[Theory]`/shared helper per store kind so both stores run identical rows). Methods:
   - `GetHighestRoomSeqAsync_NoRows_ReturnsNullForBothStores` (unknown room and a room whose rows were all removed).
   - `GetHighestRoomSeqAsync_UnorderedRows_ReturnsTheMaximumRoomSeq` (upsert seqs 3, 1, 7 in that order, expect `7L`).
   - `GetHighestRoomSeqAsync_AllZeroSeqs_ReturnsZeroNotNull` (rows with `RoomSeq` 0, expect `0L`, which locks the `null` versus `0` distinction).
   - `GetHighestRoomSeqAsync_ExpiredTopRow_IsIgnored` (seq 9 expired, seq 5 live: expect `5L`; all rows expired: expect `null`).
   - `GetHighestRoomSeqAsync_OtherRoomRows_DoNotLeak` (room A seq 4, room B seq 99: A returns `4L`).
   - `GetHighestRoomSeqAsync_AgreesWithLoadMessages_ForBothStores` (for the same fixture, the result equals `LoadMessagesAsync(room, 200)` max `RoomSeq`, or `null` when that list is empty).
   - `GetHighestRoomSeqAsync_SqliteQueryUsesRoomSeqIndex` (open the db read-only like `OpenAsync_CreatesWorkspaceDbWithUserVersion1` at `LocalWorkspaceStoreTests.cs:~75`, run `EXPLAIN QUERY PLAN` with the exact SQL text of task 2 and assert a detail row contains `ix_messages_room_seq` and no row contains `SCAN messages` without `USING`; if the plan text differs by SQLite version, assert on `ix_messages_room_seq` only).
8. `tests/app/Nx.UI.Tests/Session/ConversationSyncCursorTests.cs`: rewrite the `Start_*` tests for the new signature and keep the same decision table: `Start_NoCachedRow_UsesTheTailWindow` (`null`, theory `(500,300)`, `(50,0)`, `(0,0)`), `Start_CachedMax_ReturnsItIgnoringTheRoomTail` (`7L`, room 900 gives 7), `Start_ZeroCachedMax_StartsAtZeroWithoutFallback` (`0L`, room 900 gives 0), `Start_NegativeCachedMax_ClampsToZero` (`-4L` gives 0). Drop the now unused `Item`/`Items` helpers and usings. Keep the `Advance` and `HasNextPage` tests untouched.
9. `tests/app/Nx.UI.Tests/SocketWorkspaceOmnichannelTests.cs`: add two behaviour tests next to `LoadMessages_OmnichannelRoom_PagesUntilNotLimited` (`:104`), using `LoggedWorkspaceStore` as the store passed to `CreateSession`:
   - `LoadMessages_OmnichannelRoom_EmptyCache_StartsFromTailWindowAndReadsTheStoreOnce`: empty cache, `Conv(s_omni, lastSeq: 3)`; assert `SyncConversationAsync(s_omni, 0, ...)` is received once (identical to the existing fallback expectation), `store.HighestRoomSeqCalls == 1` and `store.LoadMessagesCalls == 1` (only the final return load, not the 200-message pre-read).
   - `LoadMessages_OmnichannelRoom_CachedMessages_StartsAfterTheHighestCachedSeq`: pre-seed the store with messages of seq 1 and 2 via `UpsertMessagesAsync` (build `ChatMessageItem`s the way the nearby `Msg` helpers do), arrange `SyncConversationAsync(s_omni, 2, ...)` to return seq 3 with `HasMore == false`; assert the call with `afterSeq == 2` was received once, the returned list has 3 items and `LoadMessagesCalls == 1`.
10. `tests/architecture/Nx.Architecture.Tests/ClientSyncHotPathStructureTests.cs` (file-based, uses the existing `Read`/`Slice` helpers): add `ConversationSync_ReadsTheHighestSeqWithoutLoadingMessages`:
    - slice `OmnichannelRoomSessionService.cs` from `"LoadMessagesAsync(Guid roomId, CancellationToken ct)"`; assert the text before `"for (int page"` contains `"GetHighestRoomSeqAsync("` and does NOT contain `"LoadMessagesAsync("`;
    - read `ConversationSyncCursor.cs` and assert it contains `"long? highestCachedSeq"` and does not contain `"ChatMessageItem"` or `"IReadOnlyList"`;
    - read `ILocalWorkspaceStore.cs` and assert it contains `"Task<long?> GetHighestRoomSeqAsync("`;
    - slice `SqliteLocalWorkspaceStore.cs` from `"GetHighestRoomSeqAsync("` and assert it contains `"ORDER BY room_seq DESC LIMIT 1"` and does not contain `"payload"` or `"Deserialize"`.
    The existing `ConversationSyncCursor_IsPureAndOwnsTheRule` assertions on `ConversationSyncCursor.Start(` in the service must still hold (the call text stays `ConversationSyncCursor.Start(`). If a pre-existing arch test in this file asserts something the new shape breaks, update that assertion minimally and say so in the PR body.

## Constraints

- Skills: `avalonia-client` (offline sync, local store), `csharp-aot`, `testing`, `do-not-do`, `review-gates`. 2-line PPN Systems Apache-2.0 header on any new file (none expected), explicit types (no `var`), `this.` on instance members where the file already uses it, no `Nx` type prefixes.
- No default interface members, no extension-method shim, no second port: one abstract member on `ILocalWorkspaceStore`, implemented by every implementer (`ILocalWorkspaceStore_HasNoMemberWithABody` must stay green).
- Plausible wrong fixes: (a) returning a plain `long` and mapping "no rows" to 0 changes the empty-cache fallback (`roomLastSeq - 200`) and the "all zero" case; (b) `SELECT MAX(room_seq)` without the expiry predicate changes the cursor when the newest rows are expired; (c) reading `highest_mod_seq` from `room_sync_state` is a different cursor (mod-seq, used by chat rooms) and is wrong here; (d) removing the final `LoadMessagesAsync` at `:132`, which the caller needs; (e) adding an index or bumping `LocalStoreSchema.CurrentVersion` (already covered, see Findings); (f) deleting or clearing local data on any path.
- Never weaken or skip an existing test. Do not add any line-count cap or pin on any source file; the new structural test checks design only.
- Do not touch push/FCM paths or the in-flight prompt 280 areas (`Nx.Domain/Push`, `IPushDeliveryStore`, `PushSql`, `PostgresPushDeliveryStore`, `satellites/Nx.FCM`).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Use `git merge origin/master` to sync with master, never any history rewrite.

## Definition of done

- [ ] `ILocalWorkspaceStore` declares `Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default)` with no body; `SqliteLocalWorkspaceStore`, `InMemoryLocalWorkspaceStore`, `LoggedWorkspaceStore` and `NotifyingStore` implement it.
- [ ] For both real stores: an unknown room returns `null`; rows with seqs 3, 1, 7 return `7L`; rows all at seq 0 return `0L`; a live seq 5 under an expired seq 9 returns `5L`; all-expired returns `null`; another room's seq 99 does not leak (tests in task 7).
- [ ] `LocalWorkspaceStoreTests.GetHighestRoomSeqAsync_SqliteQueryUsesRoomSeqIndex` shows the query plan uses `ix_messages_room_seq`; `LocalStoreSchema.cs` is unchanged and `LocalStoreSchema_StillVersion2` passes.
- [ ] `ConversationSyncCursor.Start(null, 500, 200)` returns `300`, `Start(7L, 900, 200)` returns `7`, `Start(0L, 900, 200)` returns `0`, `Start(-4L, 900, 200)` returns `0`.
- [ ] `SocketWorkspaceOmnichannelTests.LoadMessages_OmnichannelRoom_EmptyCache_StartsFromTailWindowAndReadsTheStoreOnce` passes: `SyncConversationAsync(s_omni, 0, ...)` received once, `HighestRoomSeqCalls == 1`, `LoadMessagesCalls == 1`.
- [ ] `SocketWorkspaceOmnichannelTests.LoadMessages_OmnichannelRoom_CachedMessages_StartsAfterTheHighestCachedSeq` passes: first sync request uses `afterSeq == 2`, three messages returned, `LoadMessagesCalls == 1`.
- [ ] `ClientSyncHotPathStructureTests.ConversationSync_ReadsTheHighestSeqWithoutLoadingMessages` passes and would fail if the pre-sync `LoadMessagesAsync` came back.
- [ ] `OmnichannelRoomSessionService.LoadMessagesAsync` no longer has the pre-sync `store.LoadMessagesAsync` call or the `cached` variable; the final return loads (formerly `:132` and `:136`) still exist.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel; target .csproj directly:
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any schema change, new index or local-store migration (`ix_messages_room_seq` already covers the query); `LocalStoreSchema.cs`.
- Changing `RoomSyncSessionService` (chat rooms use the mod-seq cursor), the reaction session services, `SocketWorkspaceSession.LocalCache.cs`, or the final `LoadMessagesAsync` returns.
- Wire contracts, opcodes, golden manifests, `WireProtocol.Version`, server or satellite code, push/FCM.
- Deleting or clearing local data on logout; any default interface member; raising or adding member-count or line-count caps.
