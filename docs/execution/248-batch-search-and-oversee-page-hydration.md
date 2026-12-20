# 248 — Hydrate search and oversee message pages in one batched round trip

> **Type:** perf
> **Scope:** `server/chat` persistence (`server/Nx.Infrastructure/Persistence/Chat`)
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Chat/MessagePageHydrator.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/ReactionAggregateReader.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresMessageSearchStore.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomOverseeStore.cs`
> - `tests/architecture/Nx.Architecture.Tests/MessagePageHydrationStructureTests.cs`
> - `tests/server/Nx.Application.Tests/SearchHydrationRoundTripIntegrationTests.cs` (new)

## Context

A room timeline page already hydrates its mention rows and reaction chips with one `NpgsqlBatch` (one network round trip) through `MessagePageHydrator.AttachRoomPageAsync`, and `MessagePageHydrationStructureTests` pins that. The two message search scopes (in one room, across all rooms) and the oversee history read still hydrate the same data with two further sequential commands, so each page costs three round trips (page, mentions, reactions) where two are enough. Search is the hottest of these paths (sidebar and in-chat search, debounced typing). This prompt gives cross-room pages the same single-batch hydrator, deletes the per-kind helpers that become dead, and locks both with structural and round-trip tests. No SQL text, schema, contract or wire change.

## Findings

- Verified: the room page path is batched — `server/Nx.Infrastructure/Persistence/Chat/MessagePageHydrator.cs:27-88` builds one `NpgsqlBatch` with `ChatSql.ListMessageMentionsForSeqs` and (only when a non-recalled row exists) `ChatSql.ListReactionAggregates`, then `ApplyMentions` + `ApplyAggregates`.
- Verified: in-room search hydrates sequentially: `ChatSessionQueries.AttachMentionsAsync` then `ReactionAggregateReader.AttachPageAsync` — `PostgresMessageSearchStore.cs:56-57`.
- Verified: all-rooms search hydrates sequentially: private `AttachMentionsPerRoomAsync` (`PostgresMessageSearchStore.cs:121-174`, a standalone `NpgsqlCommand` using `ChatSql.ListMessageMentionsForRoomSeqs`, `ChatSql.cs:145-152`) then `ReactionAggregateReader.AttachPageAsync` — `PostgresMessageSearchStore.cs:85-86`.
- Verified: oversee history does the same pair — `PostgresRoomOverseeStore.cs:149-155` (`AttachMentionsAsync` then `AttachPageAsync(..., viewer: null, ...)`).
- Verified: `ReactionAggregateReader.AttachPageAsync` (`ReactionAggregateReader.cs:166-194`) and `ReactionAggregateReader.LoadForMessagesAsync` (`ReactionAggregateReader.cs:59-92`) have no other caller (`rg` over `server` and `tests`: callers are only the three sites above plus `AttachPageAsync` -> `LoadForMessagesAsync`). They die with this change.
- Verified: both statements the new batch uses are already organization-scoped: `ListMessageMentionsForRoomSeqs` has `WHERE mm.organization_id = $1` (`ChatSql.cs:150`); `ListReactionAggregatesForMessages` has `WHERE organization_id = $1 AND message_id = ANY($2::uuid[])` (`ChatSql.Reactions.cs:58-64`); `$3` is the viewer and `Guid.Empty` means viewer-neutral (`ChatSql.Reactions.cs:56-57`).
- Verified: `ChatSessionQueries.AttachMentionsAsync` keeps a caller after this change (`PostgresRoomTimelineStore.cs:611`, single-message read) — do not delete it.
- Verified: existing PostgreSQL behaviour tests cover search results and oversee chips (`ChatSearchStoreIntegrationTests`, `ChatOverseeStoreIntegrationTests.ReadOverseeHistory_ReturnsReactionChips_ViewerNeutral` at line 197) and the turn-count pattern lives in `ChatReadPathRoundTripIntegrationTests` (`PgTurnCountingRelay`, `MeasureAsync` at lines 209-215, `SeedAsync` at 202-207, `AppendAsync`/`ReactAsync` helpers at 189-201). These run only in CI (Testcontainers).
- Suspected: none. The recalled-row rule must stay identical to today: mentions and chips are attached only to rows whose `RecalledAt is null` (`PostgresMessageSearchStore.cs:166-171`, `ReactionAggregateReader.cs:174-180`).

## Tasks

1. In `MessagePageHydrator.cs` add `internal static async Task<IReadOnlyList<MessageRecord>> AttachCrossRoomPageAsync(OrganizationDbSession session, OrganizationId organizationId, List<MessageRecord> page, MemberId? viewer, CancellationToken ct)`. Behaviour: return `page` untouched when `page.Count == 0`; otherwise build ONE `NpgsqlBatch(session.Connection, session.Transaction)` with (a) an `NpgsqlBatchCommand` for `ChatSql.ListMessageMentionsForRoomSeqs` with parameters `organizationId.Value`, a `Guid[]` of every row's `RoomId` (`NpgsqlDbType.Array | NpgsqlDbType.Uuid`) and a `long[]` of every row's `RoomSeq` (`NpgsqlDbType.Array | NpgsqlDbType.Bigint`) — all rows, as the old `AttachMentionsPerRoomAsync` did; (b) only when at least one row has `RecalledAt is null`, an `NpgsqlBatchCommand` for `ChatSql.ListReactionAggregatesForMessages` with `organizationId.Value`, the `Guid[]` of the non-recalled message ids, and `viewer?.Value ?? Guid.Empty`. Read mentions into a `Dictionary<(Guid RoomId, long Seq), List<MemberId>>` (private helper in the hydrator), `NextResultAsync` then `ReactionAggregateReader.ReadAggregatesAsync` for reactions, then apply: mentions to non-recalled rows only (copy the loop from `PostgresMessageSearchStore.cs:166-172`), then `ReactionAggregateReader.ApplyAggregates`. Use `NpgsqlBatchCommand` variables only (the existing structural test forbids `NpgsqlCommand cmd` and `new NpgsqlCommand(` in this file). Precondition (document in the XML summary): the session is already pinned (first command executed), like `AttachRoomPageAsync`.
2. In `PostgresMessageSearchStore.cs`: in `SearchRoomMessagesAsync` and `SearchMessagesAllRoomsAsync` replace the two hydration lines with `return await MessagePageHydrator.AttachCrossRoomPageAsync(session, organizationId, rows, memberId, ct).ConfigureAwait(false);`; delete `AttachMentionsPerRoomAsync`; remove usings that become unused so the build stays warning-free.
3. In `PostgresRoomOverseeStore.cs` (`ReadOverseeHistoryAsync`, lines 149-155) replace the `mentioned`/`hydrated` pair with one `IReadOnlyList<MessageRecord> hydrated = await MessagePageHydrator.AttachCrossRoomPageAsync(session, organizationId, rows, viewer: null, ct).ConfigureAwait(false);` — keep the audit `detail` computation and everything after it byte-for-byte.
4. In `ReactionAggregateReader.cs` delete `LoadForMessagesAsync` and `AttachPageAsync` (and their doc comments); keep `LoadAsync`, `ReadAggregatesAsync`, `AttachNeutralAsync`, `ApplyAggregates`. Update the type summary only if it becomes inaccurate.
5. Extend `tests/architecture/Nx.Architecture.Tests/MessagePageHydrationStructureTests.cs` (same class, no per-file size assertions) with:
   - `SearchStore_BothScopes_HydrateThroughTheBatchedHydrator`: read `PostgresMessageSearchStore.cs`; assert it contains `MessagePageHydrator.AttachCrossRoomPageAsync` at least twice (count occurrences) and does not contain `AttachMentionsAsync(`, `AttachMentionsPerRoomAsync`, `ReactionAggregateReader.Attach` or `ListMessageMentionsForRoomSeqs`.
   - `OverseeHistory_HydratesThroughTheBatchedHydrator`: read `PostgresRoomOverseeStore.cs`; assert it contains `MessagePageHydrator.AttachCrossRoomPageAsync` and does not contain `AttachMentionsAsync(` or `ReactionAggregateReader.Attach`.
   - `ReactionAggregateReader_HasNoPerKindCrossRoomLoaders`: reflection on `Nx.Infrastructure.Persistence.Chat.ReactionAggregateReader` (same `Infrastructure` helper and binding flags as the existing test) asserts `GetMethod("AttachPageAsync")` and `GetMethod("LoadForMessagesAsync")` are `null`.
   - `CrossRoomHydration_UsesOneBatchOfOrganizationScopedStatements`: read `MessagePageHydrator.cs`, assert it contains `ChatSql.ListMessageMentionsForRoomSeqs` and `ChatSql.ListReactionAggregatesForMessages`; reflect both constants on `ChatSql` (pattern of the existing `MessagePageHydrator_StatementsAreOrganizationScoped`) and assert each contains `organization_id = $1`.
6. Add `tests/server/Nx.Application.Tests/SearchHydrationRoundTripIntegrationTests.cs` (`[Trait("Category", "Integration")]`, same setup as `ChatReadPathRoundTripIntegrationTests`: `SendPathHarness.StartAsync`, `PgTurnCountingRelay`, relayed `NpgsqlDataSource` with `MaxPoolSize = 1`, a `PostgresMessageSearchStore` on the relayed source, plus `PostgresRoomTimelineStore` for appends). Tests, each seeding with `_harness.SeedOrganizationAsync("..", 4)` + `CreateChannelAsync`:
   - `SearchRoom_PageWithMentionsAndReactions_CostsAtMostOneMoreTurnThanEmptyPage`: measure `SearchRoomMessagesAsync` for a query that matches nothing (`emptyTurns`) vs one that matches a message with a mention and a reaction (`fullTurns`); assert `emptyTurns > 0` and `fullTurns <= emptyTurns + 1`.
   - `SearchAllRooms_TwoRooms_CostsAtMostOneMoreTurnThanEmptyPage`: same assertion for `SearchMessagesAllRoomsAsync` with matching messages in two different rooms.
   - `SearchAllRooms_HydratesMentionsAndReactions_PerRoomAndViewer`: two rooms, same `RoomSeq` in both (first message of each), different mentions and reactions in each; assert each returned row carries only its own room's mention ids, the reaction chip count is right, and `ReactedByMe` is `true` only for the viewing member (run once as the reactor, once as another member). This pins the `(room_id, seq)` keying.
   - `SearchRoom_OrganizationIsolation_HydratesNothingFromAnotherOrganization`: organization B member searching organization A's room gets an empty list (reuse harness seeding for two organizations).

## Constraints

- Every statement keeps `organization_id` in the predicate and runs inside the organization session with forced RLS; add no statement without it (`identity-and-deployment`, `do-not-do`).
- Hand-written Npgsql only; no Dapper/ORM; no reflection serializers; 2-line PPN Systems Apache-2.0 header on the new test file; explicit types (no `var`), `this.` on instance members (`csharp-aot`).
- Plausible wrong fix: concatenating mentions into the reactions SQL, or changing `ListMessageMentionsForRoomSeqs` / `ListReactionAggregatesForMessages` text. Do NOT edit any SQL constant (that would also touch `ChatSql*.cs` and the SQL smoke catalog). Another wrong fix: keying mentions by `seq` only for the cross-room path — rooms share sequence numbers, so the key must be `(room_id, seq)`.
- Do not delete `ChatSessionQueries.AttachMentionsAsync` (still used by `PostgresRoomTimelineStore.cs:611`) or `ReactionAggregateReader.LoadAsync`/`AttachNeutralAsync`.
- Do not add or modify any per-file line-count assertion; enforce design only through the structural assertions above (`testing`, `review-gates`).
- Never weaken or skip an existing test. The Postgres integration tests need Docker and run only in CI; run them locally only if Docker is available, otherwise state that in the PR.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `PostgresMessageSearchStore.SearchRoomMessagesAsync` and `SearchMessagesAllRoomsAsync`, and `PostgresRoomOverseeStore.ReadOverseeHistoryAsync`, each call `MessagePageHydrator.AttachCrossRoomPageAsync` exactly once and no longer call `AttachMentionsAsync`, `AttachMentionsPerRoomAsync` or `ReactionAggregateReader.AttachPageAsync`.
- [ ] `ReactionAggregateReader` has no `AttachPageAsync` and no `LoadForMessagesAsync` member (asserted by `ReactionAggregateReader_HasNoPerKindCrossRoomLoaders`).
- [ ] `MessagePageHydrationStructureTests.SearchStore_BothScopes_HydrateThroughTheBatchedHydrator`, `OverseeHistory_HydratesThroughTheBatchedHydrator`, `ReactionAggregateReader_HasNoPerKindCrossRoomLoaders` and `CrossRoomHydration_UsesOneBatchOfOrganizationScopedStatements` pass, and the three pre-existing tests in that class still pass unchanged.
- [ ] In CI, `SearchHydrationRoundTripIntegrationTests` pass: a non-empty search page (mentions + reactions) costs `<= emptyTurns + 1` network turns in both scopes (before this change it costs `emptyTurns + 2`), hydration is correct per `(room_id, seq)` and per viewer, and the cross-organization search returns `0` rows.
- [ ] Existing `ChatSearchStoreIntegrationTests` and `ChatOverseeStoreIntegrationTests` still pass unmodified (result shapes unchanged; oversee audit row still written in the same transaction).
- [ ] No file outside `Declared paths` changed; no migration, no contract, no manifest change; `WireProtocol.Version` untouched.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
# Integration tests need Docker (CI only for executors without Docker):
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~SearchHydrationRoundTrip|FullyQualifiedName~ChatSearchStoreIntegration|FullyQualifiedName~ChatOverseeStoreIntegration"
```

## Out of scope

- Any change to SQL constants, migrations, contracts, handlers, services or `IMessageSearchStore` / `IRoomOverseeStore` signatures.
- The per-member `AddMemberToRoomGroupAsync` + `PublishRoomListChangedAsync` loops in `RoomCreationService`, `RoomMembershipService` (in-memory realtime fan-out, a separate change touching `IRealtimeGroupManager` and its fakes).
- `RoomModerationService`, `PostgresRoomModerationStore`, `ChatDataReaderMapper`, `RoomAuthorizer` and other files owned by open PRs.
- Merging the page query itself into the batch (the hydration statements depend on its rows).
