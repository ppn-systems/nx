# 240 — Persist a pushed message and advance its sync cursor in one SQLite transaction; lock duplicate-id behaviour of the member and label replaces

> **Coordinator decisions (binding):**
> - Dev phase: no wire, contract, server or migration change; `WireProtocol.Version` stays 1; the SQLite schema (`LocalStoreSchema`, `CurrentVersion = 2`) is NOT changed.
> - Logout must not delete local data: nothing here touches sign-out, `DisposeAsync` or any file deletion.
> - Owner decision: no line-count pin, cap or budget in any test; lock the design with structural tests and behaviour tests only.
> - Architecture: no new partial file on `SocketWorkspaceSession` or `WorkspaceViewModel` (`SocketWorkspaceSessionStructureTests.s_allowedPartials` stays as is).
> - In-flight scope-down: `tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs` (owner of `LoggedWorkspaceStore`) is owned by an open PR and MUST NOT be edited here. The new store member is therefore added to `ILocalWorkspaceStore` as a **default interface method**, so `LoggedWorkspaceStore` keeps compiling unchanged and inherits the (non-atomic) default. A follow-up prompt, after the in-flight PR merges, removes the default body and adds the forwarding line to `LoggedWorkspaceStore`.
> - Never write "Org" for Organization; no `Nx` prefix on new C# type names.

> **Type:** perf
> **Scope:** `ui/storage` + `app/shell` push-persist path + client behaviour and architecture tests
> **Depends on:** 233 (merged: `git log --grep exec/233`, commit `fb1dea2d`)
> **Declared paths:**
> - `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs`
> - `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs`
> - `ui/Nx.UI.Storage/LocalStore/InMemoryLocalWorkspaceStore.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.LocalCache.cs`
> - `tests/app/Nx.UI.Tests/SocketWorkspacePushCursorTests.cs`
> - `tests/app/Nx.UI.Tests/LocalStoreSkipUnchangedMembersLabelsTests.cs`
> - `tests/app/Nx.UI.Tests/LocalStorePushCursorTransactionTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/LocalStoreCursorTransactionStructureTests.cs` (new)
>
> Not declared, do not edit: `tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs`, `Nx.UI.Tests.csproj`, `Nx.Architecture.Tests.csproj` (default globbing picks up new test files), `app/Nx.Shell/Services/RoomSyncSessionService.cs`, `LocalStoreSchema.cs`, `LocalWorkspaceStoreTests.cs`, every other file under `app/`, `client/`, `server/`, `contracts/`, `wasm/`, every `.csproj`.

## Context

Prompt 233 (diff-based member and label replace) found that the live push path does three separate store round trips per incoming message: an upsert transaction, a cursor read, then an autocommit cursor write. Each is a separate item on the store's single worker thread, and the upsert plus cursor write are not atomic (a crash between them leaves the message stored with a stale cursor, which is safe but wasteful, and a failed cursor write is invisible to the upsert). This prompt adds one `ILocalWorkspaceStore` member that does upsert + contiguous-cursor advance in ONE SQLite transaction, switches the push path to it and keeps `SocketWorkspacePushCursorTests` semantics (the cursor only advances on a contiguous `ModSeq`, never moves backwards, never advances when the upsert fails). Second, 233 left `ReplaceMembersAsync` / `ReplaceLabelsAsync` with no test for duplicate ids in the input; this prompt characterises what the code does today and locks it. Rules: `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`.

## Findings

- Verified: the push path is `PersistPushCoreAsync`: `UpsertMessagesAsync(roomId, [stored])`, then `GetHighestModSeqAsync`, then `SetHighestModSeqAsync` only when `stored.ModSeq == current + 1`, all inside a `try` that swallows non-cancellation exceptions — `app/Nx.Shell/Services/SocketWorkspaceSession.LocalCache.cs:56-83` (calls at `:67`, `:74`, `:77`). Pushes are serialised through `_persistTail` (`:47-54`).
- Verified: the only production callers of the cursor members are that method and `RoomSyncSessionService.LoadMessagesAsync` (`app/Nx.Shell/Services/RoomSyncSessionService.cs:68` read, `:106` write). The delta-sync path must read the cursor BEFORE the network call to know `since`, and has a `HasMore` branch that uses `ReplaceRoomMessagesAsync` (`:93-100`), so it is deliberately NOT changed here.
- Verified: `UpsertMessagesAsync` in the SQLite store is `BeginAsync` → `UpsertMessagesCoreAsync(roomId, messages, tx, ct)` → `tx.CommitAsync` → `PurgeIfDueAsync` — `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs:449-461`; `GetHighestModSeqAsync` is a read from `room_sync_state` (`:484-492`); `SetHighestModSeqAsync` is the upsert `ON CONFLICT(room_id) DO UPDATE SET highest_mod_seq = max(highest_mod_seq, excluded.highest_mod_seq)` in autocommit (`:496-508`). Every public member goes through `RunAsync` onto one worker (`:100-149`); calling a public member from inside a worker item would enqueue behind itself and deadlock, so the new member must reuse `UpsertMessagesCoreAsync` and raw commands with `this.Command(sql, tx)` (`:845-851`).
- Verified: the in-memory store serialises with `lock (_lock)`; cursor is `Math.Max(existing, modSeq)` — `ui/Nx.UI.Storage/LocalStore/InMemoryLocalWorkspaceStore.cs:119-128,144-161`; `UpsertCore` is its private upsert (`:276-281`).
- Verified: exactly three classes implement `ILocalWorkspaceStore` besides NSubstitute substitutes: `SqliteLocalWorkspaceStore`, `InMemoryLocalWorkspaceStore`, and in tests `NotifyingStore` (`tests/app/Nx.UI.Tests/SocketWorkspacePushCursorTests.cs:171-`) and `LoggedWorkspaceStore` (`tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs:290`, in-flight). `Substitute.For<ILocalWorkspaceStore>()` is used in `ChatReactionSessionServiceTests.cs:109` and `RoomCacheEvictionTests.cs:106` and is unaffected by a new member.
- Verified: `NotifyingStore.ArmGet`/`ArmSet` complete when `GetHighestModSeqAsync`/`SetHighestModSeqAsync` are called (`SocketWorkspacePushCursorTests.cs:171-203`); the three existing tests use them as "push processed" and "cursor advanced" signals. With the new member these two signals must be raised by the new member (see Task 4).
- Verified: existing seam for counting storage work: trigger-based `write_log` through a second raw connection, `LogCount()` — `tests/app/Nx.UI.Tests/LocalStoreSkipUnchangedWriteTests.cs:31-47,139-`; the store-call seam is the `NotifyingStore` wrapper (it sees every `ILocalWorkspaceStore` call the session makes).
- Verified (duplicate ids, SQLite today): `ReplaceMembersAsync` builds `keep` as a set of ids, deletes existing ids not in `keep`, then upserts each incoming item in order with `ordinal = i` via `ON CONFLICT(room_id, member_id) DO UPDATE ... WHERE members.ordinal <> excluded.ordinal OR members.payload <> excluded.payload` — `SqliteLocalWorkspaceStore.cs:534-592`. Table key is `(room_id, member_id)`, so duplicates collapse to ONE row; the LAST occurrence wins (its payload and its index as `ordinal`), and the row therefore sorts at the position of its last occurrence: input `[a1, b, a2]` loads as `[b, a2]`. `ReplaceLabelsAsync` is the same over `label_id` — `:618-675`, so `[a1, b, a2]` loads as `[b, a2]`.
- Verified (duplicate ids, in-memory today): `InMemoryLocalWorkspaceStore.ReplaceMembersAsync` copies the list verbatim (`_members[roomId] = [.. members.Select(...)]`, `:174-183`) and `ReplaceLabelsAsync` does `_labels = [.. labels]` (`:195-205`): duplicates are KEPT, so `[a1, b, a2]` loads as `[a1, b, a2]`. The two stores diverge; the production caller never sends duplicates (the server member and label lists are keyed by id). Do not change either store's behaviour here; characterise both.
- Suspected (confirm by running, then assert what is observed and state it in the PR description): the duplicate-id results above were derived by reading the SQL, not by running it. If the observed SQLite result differs, assert the observed result and say so; do not alter the store to match the derivation.
- Verified: existing tests that must stay green unmodified: `SocketWorkspacePushCursorTests` (its three facts keep their assertions; only the double is adapted), `SocketWorkspaceDeltaSyncTests`, `LocalWorkspaceStoreTests` (cursor scenario at `:370-386`), `LocalStoreSkipUnchangedWriteTests`, `LocalStoreSkipUnchangedMembersLabelsTests` (existing facts), `SocketWorkspaceSessionStructureTests`.

## Tasks

1. **Interface** — `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs`: add
   ```csharp
   /// <summary>
   /// Upserts one pushed message and advances the room cursor in one atomic unit: the cursor moves to
   /// <paramref name="message"/>.<c>ModSeq</c> only when that value is exactly the stored cursor plus one (a gapless
   /// stream), never backwards. When the upsert fails the cursor is untouched; when the cursor write fails the upsert
   /// is rolled back. Returns <see langword="true"/> when the cursor advanced.
   /// </summary>
   async Task<bool> UpsertPushedMessageAsync(Guid roomId, StoredMessage message, CancellationToken ct = default) { ... }
   ```
   The default body is the legacy sequence (`UpsertMessagesAsync(roomId, [message], ct)`, `GetHighestModSeqAsync`, `SetHighestModSeqAsync` when `message.ModSeq == current + 1`, return whether it set). Add `ArgumentNullException.ThrowIfNull(message)`. The default exists only so the in-flight `LoggedWorkspaceStore` compiles; Task 6 forbids relying on it in production.
2. **`SqliteLocalWorkspaceStore`** — add `public Task<bool> UpsertPushedMessageAsync(Guid roomId, StoredMessage message, CancellationToken ct = default)` (explicit override of the default, `/// <inheritdoc />`). One `this.RunAsync<bool>` item: `BeginAsync`, `UpsertMessagesCoreAsync(roomId, [message], tx, workerCt)`, `SELECT highest_mod_seq FROM room_sync_state WHERE room_id = $room` as `this.Command(sql, tx)`, and only when `message.ModSeq == current + 1` the same `INSERT ... ON CONFLICT(room_id) DO UPDATE SET highest_mod_seq = max(highest_mod_seq, excluded.highest_mod_seq)` statement as `SetHighestModSeqAsync`, also bound to `tx`; then ONE `tx.CommitAsync`, then `PurgeIfDueAsync`, return whether the cursor was written. Do not call `this.UpsertMessagesAsync`, `this.GetHighestModSeqAsync` or `this.SetHighestModSeqAsync` (they enqueue on the worker you are already on: deadlock). Keep the existing three members unchanged (the delta-sync path still uses them).
3. **`InMemoryLocalWorkspaceStore`** — add the same public member: under `lock (_lock)`, `UpsertCore(roomId, [message])`, then read `_modSeq`, set it to `message.ModSeq` only when it equals `current + 1`, return whether it did. Return `Task.FromResult`.
4. **Push path** — `SocketWorkspaceSession.LocalCache.cs`: in `PersistPushCoreAsync` replace the upsert / get / set sequence (`:67-78`) with a single `_ = await _store.UpsertPushedMessageAsync(roomId, stored, CancellationToken.None).ConfigureAwait(false);`. Keep the ordering chain, the `catch (Exception ex) when (ex is not OperationCanceledException)` best-effort block and its comment (never surface or log message content). Move the "gapless stream" comment onto the interface member.
5. **Test double** — `SocketWorkspacePushCursorTests.cs` `NotifyingStore`: add `public async Task<bool> UpsertPushedMessageAsync(...)` that forwards to `Inner`, increments a public `int PushedUpsertCalls`, raises the "processed" signal always and the "advanced" signal when the result is `true`. Rename `ArmGet`/`ArmSet` to `ArmPushProcessed`/`ArmCursorAdvanced` (update the three existing facts; assertions unchanged). Also add public counters `int UpsertCalls`, `int GetCursorCalls`, `int SetCursorCalls` incremented in the existing forwarding members (`UpsertMessagesAsync`, `GetHighestModSeqAsync`, `SetHighestModSeqAsync`). Add the fact:
   - `PushContiguousMessage_UsesOneStoreCall_AndNoSeparateUpsertOrCursorCalls`: cursor seeded to `4`, push `Snap(5, 5, "five")`, await processed; assert `PushedUpsertCalls == 1`, `UpsertCalls == 0`, `GetCursorCalls == 0` and `SetCursorCalls == 0` (the test seeds the cursor through `store.Inner`, not through the counting members), `Inner.GetHighestModSeqAsync == 5`. The old three-call path fails this (`UpsertCalls == 1`, `GetCursorCalls == 1`, `SetCursorCalls == 1`).
6. **Behaviour tests, SQLite transaction** — new `tests/app/Nx.UI.Tests/LocalStorePushCursorTransactionTests.cs` (`[Collection("Headless")]`, `IAsyncLifetime`, temp dir + `SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, DbPath)` + `SqliteConnection.ClearAllPools()` cleanup exactly like `LocalStoreSkipUnchangedWriteTests`; copy the small `Exec`, message-builder helpers locally; create SQLite triggers through a second raw read-write connection as that class does). Facts:
   - `UpsertPushedMessage_Contiguous_StoresMessageAndAdvancesCursor`: cursor `4` via `SetHighestModSeqAsync`; `UpsertPushedMessageAsync(room, new StoredMessage(m, 5, 0))` returns `true`; `GetHighestModSeqAsync == 5`; `LoadMessagesAsync` returns the message.
   - `UpsertPushedMessage_Gap_StoresMessageButKeepsCursor`: cursor `2`, message `ModSeq 4` returns `false`, cursor stays `2`, message stored.
   - `UpsertPushedMessage_OlderThanCursor_NeverMovesCursorBackwards`: cursor `10`, message `ModSeq 5` returns `false`, cursor `10`.
   - `UpsertPushedMessage_UpsertFails_CursorDoesNotAdvance`: trigger `BEFORE INSERT ON messages BEGIN SELECT RAISE(ABORT, 'x'); END`; the call throws `SqliteException`; cursor still `4`.
   - `UpsertPushedMessage_CursorWriteFails_RollsBackTheMessage`: triggers `BEFORE INSERT ON room_sync_state` and `BEFORE UPDATE ON room_sync_state` raising `ABORT`; call throws `SqliteException`; `LoadMessagesAsync` is empty (the message upsert was rolled back, which only a single transaction guarantees) and the cursor is unchanged.
   - `UpsertPushedMessage_OneCall_WritesMessageAndCursorRowsOnly`: `write_log` triggers (AFTER INSERT/UPDATE) on `messages` and `room_sync_state`; one contiguous call adds exactly two rows, one per table.
   - A second theory-free fact `UpsertPushedMessage_SameContractOnInMemoryStore` running the contiguous / gap / backwards scenarios against `InMemoryLocalWorkspaceStore` so both implementations agree.
7. **Duplicate-id tests** — extend `LocalStoreSkipUnchangedMembersLabelsTests.cs` (reuse its `Member`, `Label` builders and `store`; add a local `Dup(item)` only if needed). Facts, using `with` copies so two items share an id and differ in name:
   - `ReplaceMembers_DuplicateIds_Sqlite_LastOccurrenceWinsAndSortsAtItsPosition`: input `[a1, b, a2]` (`a2 = a1 with { DisplayName = "a2" }`) → `LoadMembersAsync` returns names `["b", "a2"]` (one row per id).
   - `ReplaceMembers_DuplicateIds_ThenRepeat_WritesNothing`: replace the same duplicate input again → `LogCount()` unchanged.
   - `ReplaceMembers_DuplicateIds_Memory_KeepsAllEntriesVerbatim`: `InMemoryLocalWorkspaceStore` returns `["a1", "b", "a2"]`. Name and doc comment must say this characterises a known divergence between the two stores and is not a requirement.
   - Same three facts for labels (`ReplaceLabels_DuplicateIds_...`, label names).
8. **Architecture tests** — new `tests/architecture/Nx.Architecture.Tests/LocalStoreCursorTransactionStructureTests.cs` (file-based like `LocalStoreReplaceStructureTests`: `File.ReadAllText(Path.Combine(RepositoryLayout.Root, ...))`; copy its `Body`/`Read` helpers locally, do not edit that file). Facts:
   - `PushPersist_UsesTheAtomicStoreMember`: slice `SocketWorkspaceSession.LocalCache.cs` from `private async Task PersistPushCoreAsync(` to end of file; contains `UpsertPushedMessageAsync(`; contains none of `GetHighestModSeqAsync(`, `SetHighestModSeqAsync(`, `UpsertMessagesAsync(`.
   - `SqliteStore_UpsertPushedMessage_IsOneTransactionOnTheWorker`: slice `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs` from `public Task<bool> UpsertPushedMessageAsync(` to the next `/// <inheritdoc />`; contains exactly one `BeginAsync(` and one `CommitAsync(`, contains `UpsertMessagesCoreAsync(` and `room_sync_state`; contains none of `this.UpsertMessagesAsync(`, `this.GetHighestModSeqAsync(`, `this.SetHighestModSeqAsync(`.
   - `EveryProductionStore_OverridesTheAtomicMember`: scan every `.cs` file under `ui/` and `app/` (skip `bin`/`obj`) whose text matches `class\s+\w+[^{;]*\bILocalWorkspaceStore\b`; require at least the two known files and that each declares `Task<bool> UpsertPushedMessageAsync(` (the default body must never be what production runs). Test doubles under `tests/` are exempt.
   - `LocalStoreSchema_StillVersion2`: `LocalStoreSchema.cs` contains `CurrentVersion = 2` (guards against a schema change in this pass).
9. Run Verification. A compile error in a file outside Declared paths is a blocker issue, not an ad-hoc edit.

## Constraints

- `avalonia-client`, `csharp-aot`: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members of the store classes, `ConfigureAwait(false)` inside the store and session code, `ConfigureAwait(true)` in tests, hand-written SQL only, existing `LocalStoreJsonContext` serialisation unchanged.
- Keep the single SQLite worker (`RunAsync`); no second connection, no lock, no cache of the last cursor, no new field.
- Wrong fix 1: implementing the new member by calling the three public store members inside one `RunAsync` item (deadlock on the worker) or by calling them in sequence from the interface default (that is the old non-atomic path under a new name).
- Wrong fix 2: dropping the `ModSeq == current + 1` contiguity check so that any push advances the cursor with `max`. That silently skips a lost lower seq (`SocketWorkspacePushCursorTests.PushSeq6Only_Seq5Lost_...` fails).
- Wrong fix 3: folding the delta-sync path (`RoomSyncSessionService.LoadMessagesAsync`) into the same member, or removing `GetHighestModSeqAsync`/`SetHighestModSeqAsync` from the interface; the sync path still needs both.
- Wrong fix 4: editing `SessionTestDoubles.cs` (in-flight) or changing either store's duplicate-id behaviour to make the two agree.
- Logout must not delete local data: this prompt adds no delete path.
- No line-count pin or cap in any test (owner decision).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `SocketWorkspacePushCursorTests.PushContiguousMessage_UsesOneStoreCall_AndNoSeparateUpsertOrCursorCalls` passes: `PushedUpsertCalls == 1`, `UpsertCalls == 0`, `GetCursorCalls == 0`, `SetCursorCalls == 0`, cursor `5`. Against the old `PersistPushCoreAsync` it fails.
- [ ] The three pre-existing `SocketWorkspacePushCursorTests` facts pass with unchanged assertions (cursor `4` after seq 6, `5` after seq 5; stays `4` when seq 5 is lost; stays `2` on a gap until delta sync, then `4`).
- [ ] `LocalStorePushCursorTransactionTests`: contiguous returns `true` and cursor `5`; gap and older-than-cursor return `false` with cursor `2` / `10`; `UpsertPushedMessage_UpsertFails_CursorDoesNotAdvance` leaves cursor `4`; `UpsertPushedMessage_CursorWriteFails_RollsBackTheMessage` leaves zero stored messages; `UpsertPushedMessage_OneCall_WritesMessageAndCursorRowsOnly` logs exactly `2` rows.
- [ ] Duplicate-id facts pass: SQLite members and labels `[a1, b, a2]` load as `["b", "a2"]` (or the observed value, stated in the PR description), a repeat of the same input writes `0` rows, in-memory loads `["a1", "b", "a2"]`.
- [ ] `LocalStoreCursorTransactionStructureTests` (`PushPersist_UsesTheAtomicStoreMember`, `SqliteStore_UpsertPushedMessage_IsOneTransactionOnTheWorker`, `EveryProductionStore_OverridesTheAtomicMember`, `LocalStoreSchema_StillVersion2`) pass.
- [ ] `SocketWorkspaceDeltaSyncTests`, `LocalWorkspaceStoreTests`, `LocalStoreSkipUnchangedWriteTests`, `SocketWorkspaceSessionStructureTests` and `LocalStoreReplaceStructureTests` pass unmodified.
- [ ] `git diff --stat` shows only the eight declared paths; `SessionTestDoubles.cs`, schema, wire and every `.csproj` untouched; `WireProtocol.Version` stays 1.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~LocalStore|FullyQualifiedName~LocalWorkspaceStore|FullyQualifiedName~SocketWorkspacePushCursor|FullyQualifiedName~SocketWorkspaceDeltaSync"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The delta-sync path (`RoomSyncSessionService.LoadMessagesAsync`: cursor read, upsert, cursor write, reload) and the `HasMore` replace branch.
- Editing `SessionTestDoubles.cs` / `LoggedWorkspaceStore`; removing the interface default body (follow-up after the in-flight PR merges: add the forwarding line to `LoggedWorkspaceStore`, delete the default, and tighten `EveryProductionStore_OverridesTheAtomicMember` to cover test doubles).
- Making the in-memory and SQLite stores agree on duplicate ids; any schema, `PRAGMA`, wire, server, UI or ViewModel change.
