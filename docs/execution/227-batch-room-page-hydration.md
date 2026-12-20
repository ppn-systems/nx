# 227 — Hydrate a room message page's mentions and reaction chips in one batched round trip (room history and room sync)

> **Coordinator decisions (binding):**
> - Dev phase: no wire, contract or migration change; `WireProtocol.Version` stays 1; golden manifests untouched; SQL text constants are not edited (the existing `ChatSql.ListMessageMentionsForSeqs` and `ChatSql.ListReactionAggregates` are reused as they are).
> - Do not touch any path in the in-flight list (`inflight.txt`). In particular do not edit `ChatSql.cs`, `ChatSql.Contacts.cs`, `ChatDataReaderMapper.cs`, `PostgresRoomStore.cs` or `InMemoryChatStore*.cs`; this prompt needs none of them.
> - Owner decision: no line-count pin, cap or budget in any test; lock the design with structural tests and behaviour tests only.
> - The executor has no Docker: Testcontainers integration tests run only in CI; they must compile locally, and the PR body must say so. Never skip or weaken a test, never write "Org", never prefix a C# type with `Nx`.

> **Type:** perf
> **Scope:** `server/chat` (read paths: `GetRoomHistoryBeforeAsync`, `SyncRoomDeltaAsync`) + architecture and CI round-trip tests
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Chat/MessagePageHydrator.cs` (new)
> - `server/Nx.Infrastructure/Persistence/Chat/ChatSessionQueries.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/ReactionAggregateReader.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomTimelineStore.cs`
> - `tests/server/Nx.Application.Tests/ChatReadPathRoundTripIntegrationTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/MessagePageHydrationStructureTests.cs` (new)
>
> Not declared, do not edit: `ChatSql*.cs`, `ChatDataReaderMapper.cs`, `PostgresMessageSearchStore.cs`, `PostgresRoomOverseeStore.cs`, `OrganizationDbSession.cs`, `server/Nx.Application/**`, `server/Nx.Abstractions/**`, `server/Nx.Domain/**`, `contracts/**`, `client/**`, `app/**`, `ui/**`, every Omnichannel file, every `.csproj`, every migration.

## Context

Audit result for the server read path of a message page (room history, sync, search): there is no N+1. A message row already carries its attachment columns and `reply_to_message_id` inline (`ChatDataReaderMapper.cs:77-120`), reply quotes are resolved on the client from ids, and mentions and reaction chips are each loaded with one `= ANY(...)` query per page (`ChatSessionQueries.cs:158-221`, `ReactionAggregateReader.cs:184-232`). Read receipts are not message-hydrated; they come from the per-room read-state request. What remains is a fixed cost: a non-empty history or sync page issues the page query, then the mention query, then the reaction query, as three sequential statements, i.e. two avoidable extra network turns after the deferred first command. Mentions and reactions depend only on the page already read and not on each other, so both can travel in one `NpgsqlBatch` (one turn) with identical results. This prompt does that for the two single-room timeline reads, which every room open, scroll-back and resync runs. Rules: `csharp-aot`, `chat-domain`, `testing`, `do-not-do`, `review-gates`.

## Findings

- Verified: `GetRoomHistoryBeforeAsync` runs the page statement as the deferred first command, then `ChatSessionQueries.AttachMentionsAsync` and `ReactionAggregateReader.AttachAsync` sequentially — `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomTimelineStore.cs:546-585` (calls at `:578-580`). `SyncRoomDeltaAsync` does the same after its delta, and after the optional newest-page statement — `PostgresRoomTimelineStore.cs:470-541` (calls at `:529-531`).
- Verified: `AttachMentionsAsync` returns early on an empty page, sends one `ListMessageMentionsForSeqs` command (`organization_id = $1 AND room_id = $2 AND seq = ANY($3)`, `ChatSql.cs:137-142`) for all messages including recalled ones, then writes `MentionIds` only for rows with `RecalledAt is null` — `ChatSessionQueries.cs:158-221`. Other callers that must keep working unchanged: `PostgresMessageSearchStore.cs:56`, `PostgresRoomOverseeStore.cs:150`, `PostgresRoomTimelineStore.cs:615` (idempotency lookup, single message).
- Verified: `ReactionAggregateReader.AttachAsync` collects the ids of non-recalled rows, returns the page untouched when there are none or the map is empty, otherwise loads `ChatSql.ListReactionAggregates` (`organization_id = $1 AND room_id = $2 AND message_id = ANY($3::uuid[])`, viewer `$4`; `ChatSql.Reactions.cs:48-54`) and rebuilds the page with `Reactions` set — `ReactionAggregateReader.cs:157-182`. `AttachAsync` has exactly two callers, both in `PostgresRoomTimelineStore.cs` (`:531`, `:580`); `AttachPageAsync`, `LoadAsync`, `LoadForMessagesAsync`, `AttachNeutralAsync` have other callers and stay.
- Verified: the aggregate parsing lives in `ReadAggregatesAsync(NpgsqlCommand, ct)` (`ReactionAggregateReader.cs:84-117`), the mention parsing is inline in `AttachMentionsAsync` (`ChatSessionQueries.cs:177-203`); both execute their own `cmd.ExecuteReaderAsync`.
- Verified: a pinned deferred session exposes `Connection` / `Transaction` only after its first command succeeded (`OrganizationDbSession.cs:34-52,166-174`); the tenant pin is therefore already confirmed before any hydration command, and `NpgsqlBatch(connection, transaction)` is the type `CreateFirstCommand` already uses (`OrganizationDbSession.cs:141-148`). There is no other `new NpgsqlBatch` in `server/`.
- Verified: existing test patterns: relay turn counting `PgTurnCountingRelay` (`tests/server/Nx.Application.Tests/PgTurnCountingRelay.cs:17`, `Turns`, `Reset`), harness `SendPathHarness` (`ChatSendPathIntegrationTests.cs`: `SeedOrganizationAsync`, `CreateChannelAsync`, `ExecAdminAsync` `:137`, `AdminRowsAsync` `:163`, `Request(room, sender, body, clientId, mentions:, replyTo:)` as used in `ChatSendRoundTripIntegrationTests.cs:89-90`), and the relative-turns style of `ChatReadPathRoundTripIntegrationTests.cs:73-110` (no absolute turn count is guessed). Structure tests read source with `RepositoryLayout.Root` and the `Body(...)` slicer in `ChatReadPathStructureTests.cs:75-91`. `Nx.Infrastructure` already exposes internals to `Nx.Application.Tests` (`Nx.Infrastructure.csproj`: `InternalsVisibleTo`).
- Verified: client side has no per-message follow-up after a history page: `grep ReplyToMessageId client app/Nx.Shell` shows only wire mapping (`SocketSession.Chat.cs:424`, `WorkspaceModelMapper.cs:55-58`), no fetch-by-id call exists.
- Suspected (do not act on it): room search (`PostgresMessageSearchStore.cs:56-57,85-86`) and oversee (`PostgresRoomOverseeStore.cs:150-153`) could use the same batching but need the cross-room reaction variant and different mention SQL; excluded to keep this slice small.

## Tasks

1. **Extract parse/apply helpers (behaviour-neutral).**
   - `ChatSessionQueries.cs`: add `internal static async Task<Dictionary<long, List<MemberId>>> ReadMentionsBySeqAsync(NpgsqlDataReader reader, CancellationToken ct)` (the existing read loop, over a reader positioned on a `seq, member_id` result) and `internal static IReadOnlyList<MessageRecord> ApplyMentions(List<MessageRecord> messages, Dictionary<long, List<MemberId>> mentionsBySeq)` (the existing `if count == 0 return` + rewrite loop: only rows with `RecalledAt is null` get `MentionIds`; same list instance semantics). Make `AttachMentionsAsync` use both, so its behaviour and statement are unchanged.
   - `ReactionAggregateReader.cs`: change the private `ReadAggregatesAsync` to `internal static async Task<Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>>> ReadAggregatesAsync(NpgsqlDataReader reader, CancellationToken ct)` over an already-open reader, and have `LoadAsync` / `LoadForMessagesAsync` execute their command and pass the reader in (statements unchanged). Add `internal static IReadOnlyList<MessageRecord> ApplyAggregates(IReadOnlyList<MessageRecord> page, Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> map)` (the existing rebuild: return `page` when `map.Count == 0`, else a new array with `Reactions` set where a chip list exists). Reuse it from `AttachPageAsync` too.
2. **New `MessagePageHydrator`** (`server/Nx.Infrastructure/Persistence/Chat/MessagePageHydrator.cs`, `internal static class`): `internal static async Task<IReadOnlyList<MessageRecord>> AttachRoomPageAsync(OrganizationDbSession session, OrganizationId organizationId, RoomId roomId, List<MessageRecord> page, MemberId viewer, CancellationToken ct)`.
   - Empty page: return `page`, send nothing (same as today).
   - Build one `NpgsqlBatch batch = new(session.Connection, session.Transaction)` (dispose it with `using`). Command A (always, page non-empty): `ChatSql.ListMessageMentionsForSeqs` with parameters `organizationId.Value`, `roomId.Value`, `long[]` of every message's `RoomSeq` typed `NpgsqlDbType.Array | NpgsqlDbType.Bigint` exactly as `AttachMentionsAsync` does (all rows, recalled included, so the statement is identical). Command B (only when at least one row has `RecalledAt is null`): `ChatSql.ListReactionAggregates` with `organizationId.Value`, `roomId.Value`, `Guid[]` of the non-recalled message ids, `viewer.Value`, same parameter order and types as `ReactionAggregateReader.LoadAsync`.
   - `await batch.ExecuteReaderAsync(ct)`; read result set 1 with `ChatSessionQueries.ReadMentionsBySeqAsync`, then `await reader.NextResultAsync(ct)` and read set 2 with `ReactionAggregateReader.ReadAggregatesAsync` (skip when command B was not added). Dispose the reader before applying.
   - Apply mentions then reactions, in that order, with `ApplyMentions` and `ApplyAggregates`, so the returned list is value-identical to `AttachMentionsAsync` followed by `ReactionAggregateReader.AttachAsync`.
   - Every statement stays organization-scoped (`organization_id = $1`); the session is already pinned, RLS still applies. No caching, no new SQL text.
3. **Use it.** In `PostgresRoomTimelineStore.SyncRoomDeltaAsync` and `GetRoomHistoryBeforeAsync` replace the two sequential calls with `MessagePageHydrator.AttachRoomPageAsync(session, organizationId, roomId, page / rows, memberId, ct)`. Delete `ReactionAggregateReader.AttachAsync` (now unreferenced). `FindMessageByIdempotencyCoreAsync` (`:615`) keeps `AttachMentionsAsync`; search and oversee are untouched.
4. **Architecture tests** — new `tests/architecture/Nx.Architecture.Tests/MessagePageHydrationStructureTests.cs` (`MessagePageHydrationStructureTests`, reuse the `RepositoryLayout.Root` + reflection style of `ChatReadPathStructureTests`; copy its small `Body` slicer locally, do not edit that file):
   - `RoomPageReads_HydrateThroughTheBatchedHydrator`: bodies of `SyncRoomDeltaAsync` and `GetRoomHistoryBeforeAsync` in `PostgresRoomTimelineStore.cs` contain `MessagePageHydrator.AttachRoomPageAsync` and contain neither `AttachMentionsAsync(` nor `ReactionAggregateReader.Attach`.
   - `ReactionAggregateReader_HasNoPerPageAttachAsync`: reflection on `Nx.Infrastructure.Persistence.Chat.ReactionAggregateReader` has no method `AttachAsync` (it must stay deleted).
   - `MessagePageHydrator_UsesOneBatch_NotPerKindCommands`: the source of `MessagePageHydrator.cs` contains `new NpgsqlBatch(` or `NpgsqlBatch batch = new(`, references `ChatSql.ListMessageMentionsForSeqs` and `ChatSql.ListReactionAggregates`, and does not contain `new NpgsqlCommand(` or `NpgsqlCommand cmd`.
   - `MessagePageHydrator_StatementsAreOrganizationScoped`: the two constants' text (via reflection on `ChatSql`, non-public static fields) each contain `organization_id = $1`.
5. **Behaviour / round-trip tests (CI, Docker)** — add to `ChatReadPathRoundTripIntegrationTests.cs` (keep the three existing tests unchanged), all comparing turns relatively so no absolute number is guessed; write every measured value to `ITestOutputHelper`:
   - `HistoryPage_MentionsAndReactions_CostSameTurnsAsMentionsOnly`: seed a room, append messages through `_harness.Request(...)` (one batch with mentions only, one room with mentions and reactions inserted via `_harness.ExecAdminAsync` into `message_reaction`, or through `PostgresMessageReactionStore` if simpler), warm each `GetRoomHistoryBeforeAsync` once, `_relay.Reset()`, measure; assert `turnsBoth == turnsMentionsOnly` (old code: both = mentions-only + 1, so this fails there).
   - `SyncRoomDelta_NonEmptyPage_TurnsAtMostEmptyPlusOne`: `turnsNonEmpty <= turnsEmptyDelta + 1` for a page that has both mentions and reactions (old code: empty + 2).
   - `HistoryPage_HydratesMentionsAndReactions_Identically`: for a seeded page with a recalled message that has a mention row and a reaction row, one live message with two mentions and two reactions (one by the viewer), and one plain message, assert on `GetRoomHistoryBeforeAsync` and `SyncRoomDeltaAsync`: `MentionIds` of the live message are the two member ids in member-id order, the recalled message has empty `MentionIds` and no `Reactions`, the viewer-flag of the viewer's chip is true and a second viewer sees false, the plain message has neither. (Existing `MessageReactionStoreIntegrationTests` and `ChatReadVisibilityStoreIntegrationTests` must keep passing untouched.)
6. Run the Verification commands. A compile error in a file outside Declared paths is a blocker issue, not an ad-hoc edit.

## Constraints

- `chat-domain` / `identity-and-deployment`: every statement keeps `organization_id` scoping on the already pinned session; do not run any tenant statement before `ExecuteFirstReaderAsync` confirmed the pin (hydration happens after it). Add no cross-organization-reachable query.
- `csharp-aot`: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members, no reflection serializers, no `System.Security.Cryptography` in `server/`, hand-written `NpgsqlDataReader` mapping only (no Dapper).
- Wrong fix 1: merging the mention and reaction SQL into one statement or editing `ChatSql*.cs` (in-flight, and the existing statements are already pinned by SQL guard tests). Batch the two existing statements instead.
- Wrong fix 2: skipping the mention query when the page has no mentions or caching reactions or mentions. Results must stay identical and authorization-fresh; only the number of round trips changes.
- Wrong fix 3: running the two statements concurrently on two connections. They must share the session transaction (consistent snapshot, one pooled connection).
- Do not add or pin any file line-count budget in any test (owner decision).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `PostgresRoomTimelineStore.SyncRoomDeltaAsync` and `GetRoomHistoryBeforeAsync` call `MessagePageHydrator.AttachRoomPageAsync` and no longer call `AttachMentionsAsync` or `ReactionAggregateReader.AttachAsync`; `ReactionAggregateReader.AttachAsync` no longer exists (`MessagePageHydrationStructureTests.RoomPageReads_HydrateThroughTheBatchedHydrator` and `ReactionAggregateReader_HasNoPerPageAttachAsync` pass).
- [ ] `MessagePageHydrator` sends mentions and reactions as two commands of one `NpgsqlBatch` over the existing `ChatSql.ListMessageMentionsForSeqs` and `ChatSql.ListReactionAggregates` (`MessagePageHydrationStructureTests.MessagePageHydrator_UsesOneBatch_NotPerKindCommands` and `MessagePageHydrator_StatementsAreOrganizationScoped` pass).
- [ ] CI-only: `ChatReadPathRoundTripIntegrationTests.HistoryPage_MentionsAndReactions_CostSameTurnsAsMentionsOnly` and `SyncRoomDelta_NonEmptyPage_TurnsAtMostEmptyPlusOne` pass (non-empty hydrated page costs one turn more than an empty page, not two).
- [ ] CI-only: `HistoryPage_HydratesMentionsAndReactions_Identically` passes (recalled rows keep no mentions or reactions; viewer flag is per viewer; mention ids ordered by member id).
- [ ] `WireProtocol.Version` stays 1; no file under `contracts/` or `tests/contracts/` changed; the three pre-existing tests in `ChatReadPathRoundTripIntegrationTests` and the existing `MessageReactionStoreIntegrationTests`, `ChatReadVisibilityStoreIntegrationTests`, `SqlTenantIsolationGuardTests` still pass unmodified.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(Integration tests need Docker and run in CI; they must compile locally.)

## Out of scope

- Batching the same hydration for room search, all-rooms search and oversee pages, and the single-message idempotency lookup (separate prompt; needs the cross-room reaction and mention SQL variants).
- Folding the page query itself into the hydration batch, any SQL-text change, index or migration, caching, and any wire contract, client or UI change.
- Read-receipt or read-state changes, and any Omnichannel read path.
