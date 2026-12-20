# 255 — Make duplicate-id member/label replace deterministic in both local stores and commit the room-sync cursor with its messages in one SQLite transaction

> **Coordinator decisions (binding):**
> - Dev phase: no wire, contract, server or migration change; `WireProtocol.Version` stays 1; the SQLite schema (`LocalStoreSchema`, `CurrentVersion = 2`) is NOT changed.
> - Logout must not delete local data: nothing here touches sign-out, `DisposeAsync` or any file deletion; Task 11 adds a structural test that locks this for the two store classes.
> - Owner decision: no line-count pin, cap or budget in any test; lock design with structural tests and behaviour tests only.
> - Architecture: no new partial file on `SocketWorkspaceSession` or `WorkspaceViewModel`.
> - Privacy: no message text is logged, no new column, nothing is stored unencrypted that the store did not already store (the database file stays encrypted when a key is supplied; this prompt adds no new persisted data).
> - No default interface members on store, service or session interfaces: `ApplyRoomSyncAsync` is an ordinary abstract member implemented by every `ILocalWorkspaceStore` implementer (the four found by grep: `SqliteLocalWorkspaceStore`, `InMemoryLocalWorkspaceStore`, test double `LoggedWorkspaceStore`, test double `NotifyingStore`).
> - Never write "Org" for Organization; no `Nx` prefix on new C# type names.

> **Type:** perf
> **Scope:** `ui/storage` local workspace store + `app/shell` room delta-sync write path + client behaviour and architecture tests
> **Depends on:** 240 (merged: `git log --grep exec/240`, commit `57194b61`)
> **Declared paths:**
> - `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs`
> - `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs`
> - `ui/Nx.UI.Storage/LocalStore/InMemoryLocalWorkspaceStore.cs`
> - `ui/Nx.UI.Storage/LocalStore/LastOccurrenceWins.cs` (new)
> - `app/Nx.Shell/Services/RoomSyncSessionService.cs`
> - `tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs`
> - `tests/app/Nx.UI.Tests/SocketWorkspacePushCursorTests.cs`
> - `tests/app/Nx.UI.Tests/LocalStoreSkipUnchangedMembersLabelsTests.cs`
> - `tests/app/Nx.UI.Tests/LocalStoreDuplicateIdParityTests.cs` (new)
> - `tests/app/Nx.UI.Tests/LocalStoreRoomSyncTransactionTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/LocalStoreCursorTransactionStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/LocalStoreReplaceStructureTests.cs`
>
> Not declared, do not edit: `tests/app/Nx.UI.Tests/LocalWorkspaceStoreTests.cs`, `LocalStoreSchema.cs`, every `.csproj`, every other file under `app/`, `client/`, `server/`, `contracts/`, `wasm/`.

## Context

Prompt 240 made the pushed-message cursor write atomic and added characterisation tests for duplicate ids, but it explicitly left two things open. (a) `ReplaceMembersAsync` / `ReplaceLabelsAsync` behave differently on duplicate ids in the two stores (SQLite collapses to the last occurrence and, on a repeat call, rewrites the flipped row twice; the in-memory store keeps every duplicate), and the tests only "characterise" that divergence. (b) The delta-sync write in `RoomSyncSessionService.LoadMessagesAsync` still stores the messages in one transaction and then writes the sync cursor in a second, separate autocommit statement. A failure between the two leaves messages stored with an old cursor (safe but wasteful: the next sync re-downloads them) and a failed cursor write is invisible to the message write. This prompt fixes the contract for (a) so both stores are identical and deterministic, and moves (b) into one store member that commits messages and cursor in one transaction. Rules: `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`.

## Findings

- Verified (b, the non-atomic pair): `RoomSyncSessionService.LoadMessagesAsync` calls `store.ReplaceRoomMessagesAsync` when `outcome.HasMore` (`app/Nx.Shell/Services/RoomSyncSessionService.cs:93-97`) or `store.UpsertMessagesAsync` when `stored.Count > 0` (`:98-101`), then, as a separate call, `store.SetHighestModSeqAsync(roomId, maxModSeq, ct)` only when `stored.Count > 0` (`:103-107`). `maxModSeq` is the maximum `snapshot.ModSeq` of the received page, computed in the loop at `:77-90` (never `HeadSeq`: hidden/expired rows would skip a gap, comment at `:105`). The cursor is read before the network call at `:68`; that read stays.
- Verified: in SQLite each of those is its own `RunAsync` item with its own transaction (`SqliteLocalWorkspaceStore.cs:449-461` upsert, `:501-519` replace) and the cursor write is an autocommit statement (`:533-547`, `INSERT ... ON CONFLICT(room_id) DO UPDATE SET highest_mod_seq = max(highest_mod_seq, excluded.highest_mod_seq)`). A public store member must not call another public member from inside a worker item (it would enqueue behind itself); it must reuse `BeginAsync`, `UpsertMessagesCoreAsync` (`:912-944`) and `this.Command(sql, tx)` (`:882-889`). `UpsertPushedMessageAsync` (`:463-499`) is the template for one transaction: one `BeginAsync`, one `CommitAsync`, then `PurgeIfDueAsync`.
- Verified: `ReplaceRoomMessagesAsync` deletes only `messages` rows of the room (`:509`), not `saved_attachments`; keep that behaviour unchanged.
- Verified: other production callers of `UpsertMessagesAsync` pass single locally-built rows with `ModSeq` 0 or the message's own mod-seq and must NOT move the cursor: `ChatMessageSendService.cs:137`, `AttachmentSessionService.cs:134`, `ChannelReactionSessionService.cs:108`, `ChatReactionSessionService.cs:81`, `OmnichannelRoomSessionService.cs:138`. So the existing members stay unchanged and the new behaviour is a new member.
- Verified: the interface has no member with a body (`ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs:1-80`). `grep -rnE "class\s+\w+\s*:[^{;(]*\bILocalWorkspaceStore\b" --include=*.cs .` finds exactly four implementers: `SqliteLocalWorkspaceStore.cs:24`, `InMemoryLocalWorkspaceStore.cs:18`, `LoggedWorkspaceStore` (`tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs:290`, forwards to an in-memory store, e.g. line 323 for `ReplaceRoomMessagesAsync`) and the nested `NotifyingStore` (`tests/app/Nx.UI.Tests/SocketWorkspacePushCursorTests.cs:193`, forwards to `Inner`). Both doubles need a one-line forwarder. `Substitute.For<ILocalWorkspaceStore>()` users are unaffected.
- Verified: the in-memory store serialises with `lock (_lock)`; its cursor is `Math.Max(existing, modSeq)` (`InMemoryLocalWorkspaceStore.cs:171-179`) and `UpsertCore` is the private upsert (`:278-296`); `ReplaceRoomMessagesAsync` is `_messages.Remove(roomId)` then `UpsertCore` (`:143-153`).
- Verified (a, duplicate ids today): SQLite `ReplaceMembersAsync` builds `keep` from ids, deletes absent rows, then upserts every incoming item with `ordinal = i` (`SqliteLocalWorkspaceStore.cs:572-632`); the table key is `(room_id, member_id)`, so a duplicate collapses to one row holding the LAST occurrence's payload and index: `[a1, b, a2]` loads as `[b, a2]`. A repeat of the same call writes the flipped row twice (the existing test asserts `baseline + 2`). `ReplaceLabelsAsync` is the same over `label_id` (`:656-711`). The in-memory store keeps duplicates verbatim: `_members[roomId] = [.. members.Select(...)]` (`InMemoryLocalWorkspaceStore.cs:192-201`) and `_labels = [.. labels]` (`:213-221`), so `[a1, b, a2]` loads as `[a1, b, a2]`.
- Verified: existing characterisation tests that this prompt rewrites (not deletes): `ReplaceMembers_DuplicateIds_Sqlite_LastOccurrenceWinsAndSortsAtItsPosition`, `ReplaceMembers_DuplicateIds_ThenRepeat_RewritesTheFlippedRowTwice_ObservedBehaviour`, `ReplaceMembers_DuplicateIds_Memory_KeepsAllEntriesVerbatim_KnownDivergenceFromSqlite` and the three `ReplaceLabels_*` equivalents — `tests/app/Nx.UI.Tests/LocalStoreSkipUnchangedMembersLabelsTests.cs:226-317`. The write counter is the trigger-based `write_log` through a second raw connection, `LogCount()` (`:22-45,332-340`).
- Verified: the production callers never send duplicate ids (`RoomSyncSessionService.cs:127-137` maps `RoomMemberSnapshot` rows keyed by member id; `ConversationLabelSessionService.cs:31`), so the chosen contract below changes no production behaviour; it only removes the divergence and the double write.
- Verified: structural tests for this area are file-based because the architecture project does not reference the UI projects: `LocalStoreCursorTransactionStructureTests.cs` (helpers `Read`, `RepositoryLayout.Root`, `EveryProductionStore_ImplementsTheAtomicMember` scans `ui` and `app`) and `LocalStoreReplaceStructureTests.cs` (helper `Body(source, startMarker)` cuts to the next `/// <inheritdoc />`).
- Verified: the sign-out data rule is already documented on the store ("The file is never deleted by this class (sign-out keeps local data)", `SqliteLocalWorkspaceStore.cs:20-23`) and neither store class contains `File.Delete` or `Directory.Delete` (`grep` over `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs` and `InMemoryLocalWorkspaceStore.cs` returns only `File.Move` in `MoveAside`, `:322-333`).
- Suspected: none. If an assertion about observed SQLite behaviour fails when first run, assert the observed value, state it in the PR description, and do not bend the store to a derivation.

## Tasks

1. **Contract (a)** — new `ui/Nx.UI.Storage/LocalStore/LastOccurrenceWins.cs` (2-line PPN Systems Apache-2.0 header): `internal static class LastOccurrenceWins` with `internal static List<T> Collapse<T>(IReadOnlyList<T> items, Func<T, Guid> key)`. Algorithm: iterate from the last index to the first, add an item when its key is not yet in a `HashSet<Guid>`, then `Reverse()` the result. Result: each id appears once, as its LAST occurrence, ordered by the position of that last occurrence (`[a1, b, a2]` -> `[b, a2]`).2. `SqliteLocalWorkspaceStore.ReplaceMembersAsync` and `ReplaceLabelsAsync`: collapse the input first (`LastOccurrenceWins.Collapse(members, static m => m.MemberId)` / `labels, static l => l.LabelId`), build `keep` from the collapsed list, and upsert the collapsed list with `ordinal` = index in the collapsed list. SQL text and the diff-based `ON CONFLICT ... WHERE` guard stay as they are. Update the `ILocalWorkspaceStore` XML docs of both members: "Duplicate ids in the input collapse to the last occurrence, kept at that occurrence's position."
3. `InMemoryLocalWorkspaceStore.ReplaceMembersAsync` and `ReplaceLabelsAsync`: apply the same `Collapse` before copying (members still strip `AvatarBytes`).
4. **Room-sync member (b)** — `ILocalWorkspaceStore`: add the abstract interface member
   ```csharp
   /// <summary>
   /// Applies one delta-sync page in one atomic unit: optionally deletes all stored messages of the room, upserts
   /// <paramref name="messages"/> (same rule as <see cref="UpsertMessagesAsync"/>), and, only when
   /// <paramref name="messages"/> is not empty, advances the room cursor to <c>max(stored cursor, highest ModSeq of messages)</c>.
   /// When any step fails nothing is changed.
   /// </summary>
   Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, CancellationToken ct = default);
   ```
   It has NO body (abstract member; no default interface method). Keep `ReplaceRoomMessagesAsync`, `UpsertMessagesAsync` and `SetHighestModSeqAsync` on the interface unchanged. Re-run `grep` for implementers before finishing; every one must implement the member.
5. `SqliteLocalWorkspaceStore`: add `public Task ApplyRoomSyncAsync(...)` (`/// <inheritdoc />`) as ONE `RunAsync` item: `BeginAsync`; when `replaceRoomMessages` run `DELETE FROM messages WHERE room_id = $room` via `this.Command(sql, tx)`; `UpsertMessagesCoreAsync(roomId, messages, tx, workerCt)`; when `messages.Count > 0` compute the maximum `ModSeq` and run the same `INSERT INTO room_sync_state ... ON CONFLICT(room_id) DO UPDATE SET highest_mod_seq = max(highest_mod_seq, excluded.highest_mod_seq)` statement as `SetHighestModSeqAsync`, bound to `tx`; exactly ONE `tx.CommitAsync`; then `PurgeIfDueAsync`. Never call `this.UpsertMessagesAsync`, `this.ReplaceRoomMessagesAsync`, `this.SetHighestModSeqAsync` or `this.GetHighestModSeqAsync` inside it (deadlock on the worker).
6. Test doubles: add `public Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, CancellationToken ct = default) => _inner.ApplyRoomSyncAsync(roomId, messages, replaceRoomMessages, ct);` to `LoggedWorkspaceStore` (`SessionTestDoubles.cs`, next to the other forwarders) and the equivalent `this.Inner.ApplyRoomSyncAsync(...)` forwarder to `NotifyingStore` (`SocketWorkspacePushCursorTests.cs`; no new counters or assertion changes there).
7. `InMemoryLocalWorkspaceStore`: add the same member under one `lock (_lock)`: optional `_messages.Remove(roomId)`, `UpsertCore`, cursor `Math.Max(existing, maxModSeq)` only when `messages.Count > 0`.
8. **Caller** — `RoomSyncSessionService.LoadMessagesAsync`: replace the replace/upsert branch and the cursor write (`:93-107`) with ONE call `await store.ApplyRoomSyncAsync(roomId, stored, outcome.HasMore, ct).ConfigureAwait(false);` made for every successful outcome (including an empty page, which with `HasMore == false` is a no-op and with `HasMore == true` clears the room as today). Delete the now-unused `maxModSeq` accumulator from the loop; keep the explanatory comment that the cursor is the highest received mod-seq, never `HeadSeq`, by moving it onto the interface member. The `catch` fallback to `store.LoadMessagesAsync` stays.
9. **Tests, behaviour (a)** — rewrite the six characterisation tests in `LocalStoreSkipUnchangedMembersLabelsTests.cs:226-317` to the new contract: the Sqlite facts keep their `[b, a2]` expectation, the `ThenRepeat` facts now assert `baseline + 0` (rename `..._ThenRepeat_WritesNothing`), the `Memory_..._KnownDivergenceFromSqlite` facts become `..._Memory_LastOccurrenceWinsAndSortsAtItsPosition` asserting `["b", "a2"]` and drop the "known divergence" comments. Then add `tests/app/Nx.UI.Tests/LocalStoreDuplicateIdParityTests.cs` (`[Collection("Headless")]`, same temp-directory `IAsyncLifetime` as `LocalStorePushCursorTests` lines 14-52) with one `[Theory]` (member data: input order as indices into a fixed list of three members/labels) run against BOTH a `SqliteLocalWorkspaceStore` and an `InMemoryLocalWorkspaceStore`, covering `[a,a]`, `[a,b,a]`, `[a,a,b]`, `[b,a,a,b]` and `[]`; assert the loaded display names/names are equal between the stores and equal to the expected last-occurrence list, and that a second identical call leaves the loaded list unchanged (deterministic). Do this for members (`ReplaceMembersAsync`/`LoadMembersAsync`) and labels (`ReplaceLabelsAsync`/`LoadLabelsAsync`).
10. **Tests, behaviour (b)** — new `tests/app/Nx.UI.Tests/LocalStoreRoomSyncTransactionTests.cs` on a real `SqliteLocalWorkspaceStore` (copy the lifecycle and the `Raw(sql)` trigger helper from `LocalStorePushCursorTransactionTests.cs`; do not add a new helper type elsewhere). Facts:
   - `ApplyRoomSync_Upsert_StoresMessagesAndAdvancesCursorToTheHighestModSeq`: messages with mod-seqs 3, 7, 5 -> `GetHighestModSeqAsync == 7`, three messages loaded.
   - `ApplyRoomSync_NeverMovesTheCursorBackwards`: cursor preset to 10 via `SetHighestModSeqAsync`, page with max 7 -> cursor stays 10.
   - `ApplyRoomSync_EmptyPage_LeavesCursorAndMessagesUntouched`.
   - `ApplyRoomSync_Replace_DropsPreviousRowsAndSetsCursor` (replace with a different message; old row gone; cursor = new max).
   - `ApplyRoomSync_EmptyReplace_ClearsTheRoomAndKeepsTheCursor`.
   - `ApplyRoomSync_CursorWriteFails_RollsBackTheMessageUpsert`: `BEFORE INSERT` and `BEFORE UPDATE` triggers on `room_sync_state` raising `ABORT`; expect `SqliteException`; messages empty and cursor unchanged.
   - `ApplyRoomSync_CursorWriteFails_RollsBackTheReplaceDelete`: seed one old message, same triggers, `replaceRoomMessages: true`; after the `SqliteException` the OLD message is still loaded (the delete rolled back).
   - `ApplyRoomSync_MessageWriteFails_LeavesCursorUntouched`: `BEFORE INSERT` trigger on `messages`.
   - `ApplyRoomSync_InMemory_MatchesSqlite_ForUpsertReplaceAndCursor` running the first, second and fourth scenario against `InMemoryLocalWorkspaceStore` and comparing loaded messages and cursor to the SQLite results.
11. **Tests, structure** — add to `LocalStoreCursorTransactionStructureTests.cs` (same class, file-based, no size assertions):
    - `RoomSync_UsesTheAtomicStoreMember`: cut the body of `LoadMessagesAsync` in `app/Nx.Shell/Services/RoomSyncSessionService.cs` (from `public async Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(` to the next `/// <summary>`); assert it contains `ApplyRoomSyncAsync(` and does NOT contain `SetHighestModSeqAsync(`, `UpsertMessagesAsync(` or `ReplaceRoomMessagesAsync(`; assert it still contains `GetHighestModSeqAsync(` (the cursor read before the network call).
    - `SqliteStore_ApplyRoomSync_IsOneTransactionOnTheWorker`: slice from `public Task ApplyRoomSyncAsync(` to the next `/// <inheritdoc />`; exactly one `BeginAsync(` and one `CommitAsync(`; contains `UpsertMessagesCoreAsync(` and `room_sync_state`; contains none of `this.UpsertMessagesAsync(`, `this.ReplaceRoomMessagesAsync(`, `this.GetHighestModSeqAsync(`, `this.SetHighestModSeqAsync(`.
    - `ILocalWorkspaceStore_HasNoMemberWithABody`: read `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs`; assert it contains `Task ApplyRoomSyncAsync(` and, with a regex over the file, that no member declaration ends in a body: `Regex.IsMatch(source, @"\)\s*(=>|\{)")` is false (all members end in `;`).
    - Extend `EveryProductionStore_ImplementsTheAtomicMember` (or add a sibling fact) so every file matched by `StoreImplementer()` also contains `Task ApplyRoomSyncAsync(`.
    - `StoreClasses_NeverDeleteTheDatabase_SoLogoutKeepsLocalData`: read `SqliteLocalWorkspaceStore.cs` and `InMemoryLocalWorkspaceStore.cs`; assert neither contains `File.Delete(`, `Directory.Delete(` or `DeleteDatabase`.
    Add to `LocalStoreReplaceStructureTests.cs`:
    - `ReplaceMembersAndLabels_CollapseDuplicateIds_InBothStores`: for both store files and both members (`public Task ReplaceMembersAsync(`, `public Task ReplaceLabelsAsync(` via `Body`), assert the body contains `LastOccurrenceWins.Collapse(`; and `LastOccurrenceWins.cs` exists, `internal static class LastOccurrenceWins`.

## Constraints

- `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`: 2-line PPN Systems Apache-2.0 header on the new files, explicit types (no `var`), `this.` on instance members, `.ConfigureAwait(false)` in `app/` and `ui/` library code and `.ConfigureAwait(true)` in tests, no reflection serialisers, AOT/trim-safe (the `Func<T, Guid>` selectors are `static` lambdas).
- Most plausible wrong fix: calling `this.UpsertMessagesAsync` + `this.SetHighestModSeqAsync` from inside the new SQLite member (each enqueues on the worker you are already on and deadlocks), or putting the cursor into `UpsertMessagesAsync` itself (that would move the cursor for sent messages, reactions and omnichannel rows, which carry mod-seq 0 or local values and must not move it).
- Do not remove `ReplaceRoomMessagesAsync`, `UpsertMessagesAsync` or `SetHighestModSeqAsync` from the interface: other production callers and `LoggedWorkspaceStore` still use them.
- Do not change the cursor semantics: it is the highest mod-seq actually received, never `HeadSeq`, and it never moves backwards.
- Do not touch sign-out, `DisposeAsync`, the media cache or any deletion path. Never log or persist anything new; the pushed/synced message text path is unchanged (rows are still JSON payloads in the (optionally keyed) database).
- Never weaken, skip or delete an existing test to get green; the six characterisation tests are rewritten, not removed, and every other existing test (`SocketWorkspaceDeltaSyncTests`, `SocketWorkspacePushCursorTests`, `LocalWorkspaceStoreTests`, `LocalStoreWorkerTests`, `LocalStoreSkipUnchangedWriteTests`) stays unmodified and green.
- Executors have no Docker: only the `Nx.UI.Tests` and `Nx.Architecture.Tests` projects are run; they use SQLite files in a temp directory, not Testcontainers.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `ReplaceMembersAsync(room, [a1, b, a2])` (`a1`/`a2` share one `MemberId`) loads as display names `["b", "a2"]` on BOTH `SqliteLocalWorkspaceStore` and `InMemoryLocalWorkspaceStore`; `ReplaceLabelsAsync([a1, b, a2])` loads as names `["b", "a2"]` on both.
- [ ] A second identical `ReplaceMembersAsync(room, [a1, b, a2])` / `ReplaceLabelsAsync([a1, b, a2])` on SQLite adds exactly `0` rows to `write_log` (`LogCount() == baseline`).
- [ ] `LocalStoreDuplicateIdParityTests` passes for inputs `[a,a]`, `[a,b,a]`, `[a,a,b]`, `[b,a,a,b]`, `[]` on both stores, for members and labels.
- [ ] `ApplyRoomSyncAsync` with mod-seqs 3, 7, 5 leaves `GetHighestModSeqAsync == 7` and three loaded messages; with the cursor preset to 10 and a page of max 7 the cursor stays `10`; an empty non-replace page changes neither messages nor cursor.
- [ ] With a failing `room_sync_state` write (`RAISE(ABORT)` trigger) `ApplyRoomSyncAsync` throws `SqliteException`, the message upsert is rolled back (`LoadMessagesAsync` empty), the replace-delete is rolled back (seeded old message still loaded) and the cursor equals its prior value; with a failing `messages` insert the cursor is unchanged.
- [ ] `RoomSyncSessionService.LoadMessagesAsync` contains `ApplyRoomSyncAsync(` and no `SetHighestModSeqAsync(`, `UpsertMessagesAsync(` or `ReplaceRoomMessagesAsync(`; `LocalStoreCursorTransactionStructureTests.RoomSync_UsesTheAtomicStoreMember` passes.
- [ ] `ILocalWorkspaceStore` has no member with a body (`LocalStoreCursorTransactionStructureTests.ILocalWorkspaceStore_HasNoMemberWithABody` passes) and all four implementers compile with `ApplyRoomSyncAsync`.
- [ ] `LocalStoreCursorTransactionStructureTests.SqliteStore_ApplyRoomSync_IsOneTransactionOnTheWorker`, `StoreClasses_NeverDeleteTheDatabase_SoLogoutKeepsLocalData` and `LocalStoreReplaceStructureTests.ReplaceMembersAndLabels_CollapseDuplicateIds_InBothStores` pass, and each would fail if the code they guard were reverted.
- [ ] Unmodified existing tests still pass: `SocketWorkspaceDeltaSyncTests`, `SocketWorkspacePushCursorTests`, `LocalWorkspaceStoreTests`, `LocalStoreWorkerTests`, `LocalStoreSkipUnchangedWriteTests`, `LocalStorePushCursorTransactionTests`.
- [ ] `LocalStoreSchema.CurrentVersion` is still `2`; `git diff --name-only` shows only `Declared paths`.
- [ ] All `Verification` build and test commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~LocalStore|FullyQualifiedName~LocalWorkspaceStore|FullyQualifiedName~SocketWorkspaceDeltaSync|FullyQualifiedName~SocketWorkspacePushCursor"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Making `ReplaceRoomsAsync`, `UpsertRoomAsync` or draft/saved-attachment writes dedupe or transactional beyond what they are today.
- Any change to the push path (`UpsertPushedMessageAsync`), the message expiry/purge logic, the schema, the key store, or sign-out behaviour.
- Moving the cursor read (`GetHighestModSeqAsync`) into the sync transaction: it must happen before the network call.
- Any wire, contract, server or migration change.
