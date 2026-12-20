# 287 — Pin and unpin a message in fewer round trips (deferred session, batched write and chips)

> **Type:** perf
> **Scope:** `server/chat` (message pin store, reaction aggregate reader), `tests/server`, `tests/architecture`
> **Depends on:** 285 (merged: `ChatSessionQueries.AllocateNextRoomSeqFirstAsync`, `ReactionAggregateReader.AddNeutralAggregateCommand`, `MutationRoundTripStructureTests`, `ChatMutationRoundTripIntegrationTests`); 284 (in flight) owns only `wasm/` files and none of these
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresMessagePinStore.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/ReactionAggregateReader.cs`
> - `tests/architecture/Nx.Architecture.Tests/MutationRoundTripStructureTests.cs`
> - `tests/server/Nx.Application.Tests/ChatMutationRoundTripIntegrationTests.cs`

## Context

Prompt 285 moved reaction, edit and recall to a deferred organization session (the tenant pin and the room sequence allocation share the first round trip) and to `NpgsqlBatch` for consecutive statements, and left `PostgresMessagePinStore` as an explicit follow-up. Pin and unpin are the same shape and are the last chat message mutation that still opens with `OrganizationDbSession.OpenAsync` (a separate tenant-pin turn), allocates the sequence with its own `NpgsqlCommand`, then pays one more turn for the pin `UPDATE` and one more for the viewer-neutral reaction chips. This prompt applies the 285 shape to that one store: no port, SQL, schema, wire or contract change (`AGENTS.md`: Npgsql hand-written SQL, no ORM; per-organization isolation fail-closed).

## Findings

- Verified: `SetMessagePinnedAsync` opens non-deferred (`PostgresMessagePinStore.cs:38-40`), allocates with a hand-built command on `ChatSql.AllocateNextRoomSeq` (`:43-55`; a non-`long` scalar returns `null`), runs `ChatSql.SetMessagePinned` with parameters organization, room, message, `pinned_at` (`isPinned ? nowUtc : DBNull`), `pinned_by` (`isPinned ? actorId : DBNull`), `modSeq` (`:57-73`), returns `null` without commit when no row came back (`:75-79`), else calls `ReactionAggregateReader.AttachNeutralAsync` (a third statement, `:81`) and commits (`:82`). That is 5 turns on success (tenant pin, allocate, update, chips, commit) against the already deferred `GetRoomAsync` at about `T`.
- Verified: `ChatSql.SetMessagePinned` is a single `UPDATE message ... WHERE organization_id = $1 AND room_id = $2 AND id = $3 AND recalled_at IS NULL AND (expires_at IS NULL OR expires_at > now()) RETURNING {MessageColumns}` (`ChatSql.cs:482-489`); it takes the message row lock itself, so there is no separate lock statement to batch and no decision between statements (unlike edit, which must read the locked row first).
- Verified: the edit store already does exactly the target shape for its tail: `OpenDeferredAsync`, `ChatSessionQueries.AllocateNextRoomSeqFirstAsync` (null returns `NotFound`), then one `NpgsqlBatch` of the write plus `ReactionAggregateReader.AddNeutralAggregateCommand`, reading the row, `NextResultAsync`, `ReadAggregatesAsync`, `ApplyNeutral`, then commit (`PostgresMessageMutationStore.cs:46-103`, batch at `:72-99`). `AllocateNextRoomSeqFirstAsync` is `ChatSessionQueries.cs:23` and requires a session from `OpenDeferredAsync` (doc, `:14-17`).
- Verified: row-returning order is safe without `AdvanceToRowSetAsync` because `SetMessagePinned` is the first batch statement and always yields a result set (zero or one row); the aggregate statement is second.
- Verified: after this change `ReactionAggregateReader.AttachNeutralAsync` (`ReactionAggregateReader.cs:90-104`) has no caller, and `LoadAsync` (`:20-53`) is called only by `AttachNeutralAsync` (repo-wide search of `server/` and `tests/`: the only `AttachNeutralAsync` caller is `PostgresMessagePinStore.cs:81`; `MessagePageHydrator` uses `ReadAggregatesAsync` and `ApplyAggregates`, `MessagePageHydrator.cs:82-87,161-174`). Both become dead code; the `<see cref="AttachNeutralAsync"/>` doc at `:106` must be reworded.
- Verified: existing behaviour tests already cover the pin outcomes and need no change: `MessagePinStoreIntegrationTests` (`SetMessagePinned_Success_AllocatesExactlyOneSeq`, `_UnknownMessage_ReturnsNullAndLeavesLastSeq`, `_RecalledMessage_...`, `_MessageFromOtherRoom_...`, `_UnknownRoom_ReturnsNullAndWritesNothing`, `_AfterFailedPin_NextAppendGetsContiguousSeq`), plus `ChatReadVisibilityStoreIntegrationTests` and `MessageReactionStoreIntegrationTests:279` which call the store. `RoomPreferenceService.SetMessagePinnedAsync` (`RoomPreferenceService.cs:183-224`) only calls the port and is untouched.
- Verified, other stores: of the remaining non-deferred `OpenAsync` call sites in `server/Nx.Infrastructure/Persistence/Chat` (`ConversationLabelStore:40,57`, `FriendshipStore:96`, `RoomInvitationStore:154`, `RoomModerationStore:217`, `RoomOverseeStore:46,113`, `RoomSendPrecheckStore:52`, `RoomStore:294,345`, `RoomTimelineStore:53,275`) none is the same shape (allocate seq first, then a write, then chips). `HideMessageForMemberAsync` (delete-for-me) is already deferred (`PostgresRoomPreferenceStore.cs:126` uses `CreateFirstCommand`). No room-pins list store method exists on master (`IMessagePinStore` has only `SetMessagePinnedAsync`; no `ListPinned` anywhere in `server/`). See Out of scope for why each remaining site is excluded.
- Suspected: none.

## Tasks

1. `PostgresMessagePinStore.cs`: rewrite `SetMessagePinnedAsync` (signature, `///<inheritdoc />` and constructor unchanged):
   - Open with `OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct)` (same `await using (session.ConfigureAwait(false))` form as `PostgresMessageMutationStore.EditMessageAsync`).
   - `long? allocated = await ChatSessionQueries.AllocateNextRoomSeqFirstAsync(session, organizationId, roomId, ct).ConfigureAwait(false);` if it is not `{ } modSeq`, `return null;` (room missing in this organization; nothing committed).
   - One `using (NpgsqlBatch batch = new(session.Connection, session.Transaction))` with, in this order: (1) `NpgsqlBatchCommand pin = new(ChatSql.SetMessagePinned)` with the same six parameters in the same order as today (`organizationId.Value`, `roomId.Value`, `messageId.Value`, `isPinned ? nowUtc : DBNull.Value`, `isPinned ? actorId.Value : DBNull.Value`, `modSeq`); (2) `_ = ReactionAggregateReader.AddNeutralAggregateCommand(batch, organizationId, roomId, messageId);`.
   - `ExecuteReaderAsync`; `if (!await reader.ReadAsync(ct)) return null;` (no row: unknown message, other room, recalled or expired; `return` leaves the transaction uncommitted so `OrganizationDbSession.DisposeAsync` rolls back and the allocated seq is not consumed); else `ChatDataReaderMapper.ReadMessageRowAsync(reader, ct)`, `NextResultAsync`, `ReactionAggregateReader.ReadAggregatesAsync(reader, ct)`, `ReactionAggregateReader.ApplyNeutral(updated, map)`.
   - Dispose the reader and batch, then `await session.CommitAsync(ct)` and return the record. Exactly one commit, only on the success path. Every exception propagates uncaught so the session disposes uncommitted (rollback).
   - Remove the hand-built `NpgsqlCommand` blocks, the non-deferred `OpenAsync` and the `AttachNeutralAsync` call. Add `using System.Collections.Generic;` and `using Nx.Contracts.Chat;` only if the compiler requires them for `Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>>` (copy the usings of `PostgresMessageMutationStore.cs`).
2. `ReactionAggregateReader.cs`: delete `LoadAsync` and `AttachNeutralAsync`; keep `ReadAggregatesAsync`, `AddNeutralAggregateCommand`, `ApplyNeutral`, `ApplyAggregates` unchanged. Change the doc of `AddNeutralAggregateCommand` to "Adds the viewer-neutral aggregate statement for one message to <paramref name="batch"/>" (drop the `<see cref="AttachNeutralAsync"/>`), and the type summary to say it reads aggregates from an open reader or batch. Remove any `using` that becomes unused (the build treats warnings as errors).
3. `MutationRoundTripStructureTests.cs` (extend; do not weaken any existing assertion):
   - Add `PinStore_UsesDeferredSessionAndOneBatch`: source of `PostgresMessagePinStore.cs` must contain `OpenDeferredAsync`, `AllocateNextRoomSeqFirstAsync`, `ChatSql.SetMessagePinned`, `AddNeutralAggregateCommand`, `ApplyNeutral`, `CommitAsync`; `Count(source, "OpenDeferredAsync") == 1`; `CountBatches(source) == 1`; `Count(source, "CommitAsync(") == 1`; must not contain `.OpenAsync(`, `new(ChatSql.`, `NpgsqlCommand `, `AttachNeutralAsync`. Order assertion: index of `AllocateNextRoomSeqFirstAsync` is less than index of `ChatSql.SetMessagePinned` (allocation is first, room lock before message lock).
   - Add `ReactionAggregateReader_HasNoPerStatementLoad`: source of `ReactionAggregateReader.cs` contains `AddNeutralAggregateCommand`, `ReadAggregatesAsync`, `ApplyNeutral`, `ApplyAggregates` and does not contain `AttachNeutralAsync` or `LoadAsync` (the dead per-statement path must not return).
   - Add `"SetMessagePinned"` to the constant-name array in `MutationStatements_AreOrganizationScoped` (it asserts `organization_id = $1`).
4. `ChatMutationRoundTripIntegrationTests.cs` (CI-only, `[Trait("Category","Integration")]` already on the class): add a `PostgresMessagePinStore _pins` field built in `InitializeAsync` on `_relayed` next to `_reactions`/`_mutations`, and these tests using the existing `SeedAsync`, `AppendAsync`, `BaselineAsync`, `MeasureSecondAsync` helpers (bound derivations follow the existing ones: the deferred session pays begin+allocate in one turn, so pin costs allocate, batch and commit against `T`'s open/query/commit):
   - `PinMessage_Updated_TakesAtMostGetRoomTurnsPlusOne`: `call(0)` and `call(1)` both `_pins.SetMessagePinnedAsync(organization, room, message.Id, members[0], isPinned: true, _harness.Now)`; assert a non-null result with `IsPinned == true` and `turns <= baseline + 1`.
   - `UnpinMessage_Updated_TakesAtMostGetRoomTurnsPlusOne`: `call(0)` pins, `call(1)` unpins (`isPinned: false`); assert non-null with `IsPinned == false` and `PinnedAt is null`, and `turns <= baseline + 1`.
   - `PinMessage_UnknownMessage_TakesAtMostGetRoomTurnsPlusOneAndConsumesNoSeq`: pin a `new MessageId(Guid.CreateVersion7())`; assert `null` result both calls, `turns <= baseline + 1`, and `last_seq` read through `_harness.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value)` unchanged between before and after the measured call.
   - `PinMessage_ResultMatchesTheStoredState`: after one reaction by `members[1]` and one pin, the returned `ModSeq` equals `SELECT mod_seq FROM message WHERE id = $1`, `PinnedAt` is not null, and `Reactions` holds one chip with `Count == 1` and `ReactedByMe == false` (viewer-neutral).
   - Do not edit `MessagePinStoreIntegrationTests` (it already pins seq rollback and cross-room behaviour).

## Constraints

- Reuse `ChatSql.SetMessagePinned` and `ChatSql.AllocateNextRoomSeq` unchanged: no SQL text, no parameter order, no `organization_id = $1` predicate changes (`identity-and-deployment`, `do-not-do`). The deferred session still confirms the tenant pin before any other statement is observed (`OrganizationDbSession.cs`, 285 constraint).
- Lock order is unchanged: room row (sequence allocation) first, then the message row inside the pin `UPDATE`, matching send, edit, recall and reaction (`chat-domain`). Never run the pin `UPDATE` before the allocation; never allocate after it.
- A pin that matches no row, an unknown room, or any exception must not commit: the monotonic `RoomSeq` / `mod_seq` stays contiguous (`SetMessagePinned_AfterFailedPin_NextAppendGetsContiguousSeq` must still pass). The wrong fix is to commit early or to wrap the pin in a try/catch that returns `null`.
- Do not add an interface method or a default interface member; `IMessagePinStore` stays exactly `SetMessagePinnedAsync` (`ChatPersistenceStructureTests`). No wire, contract, schema or migration change; no new packet; `WireProtocol.Version` stays 1.
- Do not fold the aggregate read into the pin SQL as a CTE/sub-select: it changes a shared constant (`MessageColumns`) used by every message reader.
- C# 14 / Native AOT discipline: explicit types (no `var`), `this.` on instance members and `_fields` per the file's existing style, `.ConfigureAwait(false)` in `server/`, no LINQ added, no `System.Security.Cryptography` (`csharp-aot`). Never write "Org" for Organization. If the branch needs updating, use `git merge origin/master`, never a rebase.
- Never weaken or delete an existing assertion; add only. No file line-count tests.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue. Integration tests need Docker and run only in CI; the executor cannot run them, so mirror the existing tests' structure exactly and derive every bound from the measured `GetRoomAsync` turns.

## Definition of done

- [ ] `PostgresMessagePinStore.SetMessagePinnedAsync` opens with `OpenDeferredAsync`, allocates through `ChatSessionQueries.AllocateNextRoomSeqFirstAsync`, sends exactly one `NpgsqlBatch` (`ChatSql.SetMessagePinned` then the neutral aggregate command) and commits exactly once, on the success path only (`MutationRoundTripStructureTests.PinStore_UsesDeferredSessionAndOneBatch` passes).
- [ ] `ReactionAggregateReader.cs` contains neither `AttachNeutralAsync` nor `LoadAsync` (`MutationRoundTripStructureTests.ReactionAggregateReader_HasNoPerStatementLoad` passes) and `MessagePageHydrationStructureTests` still passes unchanged.
- [ ] `MutationRoundTripStructureTests.MutationStatements_AreOrganizationScoped` passes with `SetMessagePinned` added (14 constants, each containing `organization_id = $1`).
- [ ] CI-only: `ChatMutationRoundTripIntegrationTests.PinMessage_Updated_TakesAtMostGetRoomTurnsPlusOne` and `UnpinMessage_Updated_TakesAtMostGetRoomTurnsPlusOne` pass with `turns <= T + 1` (before this change about `T + 3`), and `PinMessage_UnknownMessage_TakesAtMostGetRoomTurnsPlusOneAndConsumesNoSeq` passes with `null` returned and `room.last_seq` unchanged.
- [ ] CI-only: `PinMessage_ResultMatchesTheStoredState` passes (`ModSeq` equals the stored `mod_seq`; one chip, `Count == 1`, `ReactedByMe == false`).
- [ ] `MessagePinStoreIntegrationTests`, `ChatReadVisibilityStoreIntegrationTests` and `ChatPersistenceStructureTests` pass unchanged.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)` (integration tests are skipped locally and run in CI).

## Verification

```pwsh
# Run sequentially, never in parallel, and target .csproj directly:
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Every other chat store that still calls `OpenAsync`, because none is proven identical in shape (no seq allocation first followed by a write and chips): `PostgresRoomTimelineStore.AppendMessageAsync` (already batched and pinned by the send-path tests; its idempotency lookup must precede the room lock) and its duplicate-retry read; `PostgresRoomStore.JoinPublicChannelAsync` / `AddRoomMembersAsync` (the membership-change lock result feeds `JoinedSeq`, a different lock and a data dependency); `PostgresRoomModerationStore.DeleteRoomAsync` (cold, member read feeds the result); `PostgresRoomOverseeStore`, `PostgresRoomInvitationStore`, `PostgresFriendshipStore`, `PostgresConversationLabelStore` (cold administrative paths with their own decisions between statements); `PostgresRoomSendPrecheckStore` (already one batch after a non-deferred open; a separate deferred-open prompt if wanted); `ChatSessionQueries.RemoveRoomMemberAsync` (membership, cold).
- Delete-for-me / hide (`HideMessageForMemberAsync`) is already deferred (`PostgresRoomPreferenceStore.cs:126`); there is no room-pins list query to optimize on master.
- Changing `RoomPreferenceService` guards (`GetRoomAsync` + `GetRoomMemberAsync` before the pin, `RoomPreferenceService.cs:183-224`), which is a separate Application-layer change to `IRoomAccessStore` consumers; the in-memory `InMemoryChatStore` double; any port, SQL, schema, wire, contract or packet change; any new line-count test; and anything under `wasm/` (owned by 284).
