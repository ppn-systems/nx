# 212 — Cut avoidable chat read-path round trips: drop the unread room head-seq statement, open member reads deferred, skip the unused prior-read lookup, and stop LINQ in the read-state reply

> **Type:** perf
> **Scope:** `server/chat` (read paths: SyncRoom, MarkRoomRead, typing, read states, and every service that reads one room member)
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Abstractions/Persistence/Chat/IRoomTimelineStore.cs`
> - `server/Nx.Abstractions/Chat/SyncRoomResult.cs`
> - `server/Nx.Application/Chat/RoomSyncService.cs`
> - `server/Nx.Application/Chat/RoomMessagingService.cs`
> - `server/Nx.Application/Chat/RoomPresenceService.cs`
> - `server/Nx.Handlers/Chat/ChatPresenceHandlers.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/ChatSessionQueries.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomStore.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomTimelineStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs`
> - `tests/server/Nx.Application.Tests/ChatConcurrentSendPublishOrderCharacterizationTests.cs`
> - `tests/server/Nx.Application.Tests/ChatReadVisibilityTests.cs`
> - `tests/server/Nx.Application.Tests/ChatReadVisibilityStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/MessageMutationStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/MessageReactionStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/PostgresChatStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/ChatRoomServiceTests.cs`
> - `tests/server/Nx.Application.Tests/RoomPresenceServiceTests.cs`
> - `tests/server/Nx.Application.Tests/RoomMarkReadPriorLookupTests.cs` (new)
> - `tests/server/Nx.Application.Tests/ChatReadPathRoundTripIntegrationTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/ChatReadPathStructureTests.cs` (new)
>
> Not declared, do not edit: `server/Nx.Infrastructure/Migrations/**` (no migration here), `ChatDataReaderMapper.cs`, `PostgresFriendshipStore.cs`, `PostgresRoomInvitationStore.cs`, `server/Nx.Domain/**`, `contracts/**`, `tests/contracts/**` (no wire change), every Omnichannel file, `app/**`, `ui/**`, `client/**`, every `.csproj`.

## Context

The chat read path is the hottest server path: every room open runs `SyncRoom`, every scroll/focus runs `MarkRoomRead`, every keystroke burst runs typing, and ten services call `IRoomStore.GetRoomMemberAsync`. Each service call opens its own pooled connection and transaction, and a tenant session that opens with `OrganizationDbSession.OpenAsync` pays one extra network turn for the `set_config` pin that `OpenDeferredAsync` folds into the first command's batch (`server/Nx.Infrastructure/Persistence/OrganizationDbSession.cs:10-17`). This prompt removes four avoidable costs found by audit, without changing a single status code, wire field or visible behaviour: (1) a per-sync statement whose result nothing reads, which also forces the real delta query into a second turn; (2) two member reads that still use the non-deferred open; (3) a member read in `MarkRoomRead` whose only consumer is a receipt that cannot be published for large rooms; (4) LINQ plus un-sized list growth in the read-state reply. Rules: `csharp-aot`, `chat-domain`, `testing`, `do-not-do`, `review-gates`. Wire contracts, `WireProtocol.Version` (stays 1), golden manifests and migrations are untouched.

## Findings

- Verified: `PostgresRoomTimelineStore.SyncRoomDeltaAsync` runs `ChatSql.GetRoomHeadSeq` as the first (pin-carrying) command, then the delta query as a second, separate `NpgsqlCommand` — `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomTimelineStore.cs:472-505`. The head value is returned as tuple item 1 and copied to `SyncRoomResult.HeadSeq` — `server/Nx.Application/Chat/RoomSyncService.cs:127-137`, `server/Nx.Abstractions/Chat/SyncRoomResult.cs:22-23`, `server/Nx.Abstractions/Persistence/Chat/IRoomTimelineStore.cs:48`.
- Verified: nothing consumes it outside tests. The wire reply sets only `Status`, `RoomId`, `HasMore`, `Messages` — `server/Nx.Handlers/Chat/ChatHandlers.cs:178-190`; the `SyncRoomReply.HeadSeq` field was already removed and is pinned removed by `tests/contracts/Nx.Contracts.Tests/WireNamingConventionTests.cs:127-133`. The client explicitly never uses a head as cursor — `app/Nx.Shell/Services/RoomSyncSessionService.cs:105`. `ChatSql.GetRoomHeadSeq` (`server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs:260-264`) has exactly one reference (`PostgresRoomTimelineStore.cs:487`).
- Verified: test readers of the head: `ChatRoomServiceTests.cs:366` (service `HeadSeq`), `ChatReadVisibilityStoreIntegrationTests.cs:167-179` (via the `DeltaAsync` helper `:337-341`), `MessageMutationStoreIntegrationTests.cs:164-165,183-184`, `MessageReactionStoreIntegrationTests.cs:292-294`, `PostgresChatStoreIntegrationTests.cs:178-182`. Tuple implementers/forwarders: `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs:640-662`, `ChatConcurrentSendPublishOrderCharacterizationTests.cs:184-185`, `ChatReadVisibilityTests.cs:353-` (plus deconstruction at `:150`).
- Verified: `PostgresRoomStore.GetRoomMemberAsync` (`:59-72`) and `ListRoomMembersAsync` (`:75-87`) open with `OrganizationDbSession.OpenAsync` and run one read statement through `ChatSessionQueries.GetRoomMemberCoreAsync` / `ListRoomMembersCoreAsync` (`ChatSessionQueries.cs:135-157,159-180`), while the sibling `GetRoomAsync` (`:31-56`) already uses `OpenDeferredAsync` + `CreateFirstCommand` + `ExecuteFirstReaderAsync`. `GetRoomMemberCoreAsync` has exactly one caller (`PostgresRoomStore.cs:70`); `ListRoomMembersCoreAsync` has two (`PostgresRoomStore.cs:85`, `PostgresRoomModerationStore.cs:189`, a multi-statement session that must keep using it).
- Verified: callers of `GetRoomMemberAsync`: `RoomSyncService.cs:116,174`, `RoomMessagingService.cs:311`, `RoomPresenceService.cs:145`, `CallerRoomAccessGuard.cs:84` (used by 10 call sites in Board, MessageAction, Preference, Reaction, Moderation, Storage services), plus invitation/membership/moderation. `ListRoomMembersAsync` is called per read-state request (`RoomPresenceService.cs:98-100`).
- Verified: `MarkRoomReadAsync` in `RoomMessagingService` (`:285-338`) reads `prior = GetRoomMemberAsync` (`:310-312`) before the mark, but `prior` is used only at `:330` (`prior is not null && updated.LastReadSeq > prior.LastReadSeq`) to gate `PublishReadReceiptAsync`, which returns immediately unless `_presence`/`_organizations` are set and `ChatReceiptPolicy.IsSmallRoom(room.MemberCount)` (`:344-346`; `IsSmallRoom` is `server/Nx.Domain/Chat/ChatReceiptPolicy.cs:18`). For a room larger than the small-room limit the lookup can never matter.
- Verified: `RoomPresenceService.GetRoomReadStatesAsync` builds `List<MemberId> ids = []` / `List<long> seqs = []` without capacity (`RoomPresenceService.cs:104-105`), and the handler copies through `[.. ids.Select(static m => m.Value)]` (`ChatPresenceHandlers.cs:106`) and `[.. ReadSeqs]` (`:107`).
- Verified: existing test patterns to reuse: wire-turn counting with `PgTurnCountingRelay` (`tests/server/Nx.Application.Tests/PgTurnCountingRelay.cs:17`, `Turns`, `Reset`) and `SendPathHarness` (`ChatSendPathIntegrationTests.cs:37-`, exposes `Rooms`, `Timeline`, `RuntimeConnectionString`, `SeedOrganizationAsync`, `CreateChannelAsync`), wired as in `ChatSendRoundTripIntegrationTests.cs:36-60` (relayed `NpgsqlDataSource`, `MaxPoolSize = 1`). Architecture tests read source via `RepositoryLayout.Root` and reflection (`ChatRoomLifecycleStructureTests.cs:26-35,38-`). Docker tests run only in CI; the executor cannot run them.
- Suspected (do not act on it): batching `AttachMentionsAsync` and `ReactionAggregateReader.AttachAsync` into one `NpgsqlBatch` would save one more turn on non-empty syncs; excluded here because it needs `ChatDataReaderMapper` changes (in-flight).

## Tasks

1. **Remove the unread head sequence.**
   - `IRoomTimelineStore.SyncRoomDeltaAsync` returns `Task<(bool Limited, IReadOnlyList<MessageRecord> Messages)>` (update the XML summary; the doc must not mention a head).
   - `SyncRoomResult`: delete `HeadSeq`.
   - `RoomSyncService.SyncRoomAsync`: deconstruct `(bool limited, IReadOnlyList<MessageRecord> messages)` and delete the `HeadSeq = headSeq` line.
   - `ChatSql.cs`: delete the `GetRoomHeadSeq` constant.
   - `PostgresRoomTimelineStore.SyncRoomDeltaAsync`: delete the head block; make the delta query the first command: `NpgsqlBatchCommand first = session.CreateFirstCommand(ChatSql.SyncRoomDelta)`, add the same five parameters in the same order, `NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct)`, same loop. The newest-page branch, `AttachMentionsAsync` and `ReactionAggregateReader.AttachAsync` stay exactly as they are (they use `session.Connection`, which is valid after the first command ran).
   - Test doubles and tests: update `InMemoryChatStore.SyncRoomDeltaAsync` (drop `headSeq` and the `_rooms` lookup used only for it), the two forwarders, and every deconstruction listed in Findings to the two-tuple. In `ChatReadVisibilityStoreIntegrationTests` change the helper to `Task<(bool Limited, long[] Seqs)> DeltaAsync` and delete the `strangerHead`/`crossHead` assertions (`:171-179`); rename `SyncRoomDelta_NonMember_ReturnsNoRowsButHeadSeq` to `SyncRoomDelta_NonMember_ReturnsNoRowsAndNotLimited`, keeping the empty/not-limited/cross-organization assertions. In `MessageMutationStoreIntegrationTests` (`:164-165,183-184`) and `MessageReactionStoreIntegrationTests` (`:292-294`) replace the `head` assertions with the existing `this.LastSeqAsync(room)` helper (`MessageMutationStoreIntegrationTests.cs:244`; add the same private helper to the reaction test class if it lacks one) so the room head is still asserted from the database, not from the removed field. In `PostgresChatStoreIntegrationTests.cs:178-182` drop `organizationBHead` and keep `Assert.Empty(organizationBDelta)`. In `ChatRoomServiceTests.cs:366` delete the `HeadSeq` assertion (the `[4L, 5L]` message-seq assertion on the next line already proves the newest page).
2. **Open the two member reads deferred.** In `PostgresRoomStore`: `GetRoomMemberAsync` uses `OpenDeferredAsync`, `CreateFirstCommand(ChatSql.GetRoomMember)`, the three parameters in the existing order, `ExecuteFirstReaderAsync`, and `ChatDataReaderMapper.ReadRoomMemberAsync`; `ListRoomMembersAsync` the same with `ChatSql.ListRoomMembers` (two parameters) and a `List<RoomMemberRecord>` sized with no guess (members are unbounded). Then delete `ChatSessionQueries.GetRoomMemberCoreAsync` (its only caller is gone; leave `ListRoomMembersCoreAsync`, still used by `PostgresRoomModerationStore.cs:189`). SQL text is unchanged.
3. **Skip the prior read when no receipt can follow.** In `RoomMessagingService.MarkRoomReadAsync`, read `prior` only when `_presence is not null && _organizations is not null && ChatReceiptPolicy.IsSmallRoom(room.MemberCount)`; otherwise `prior = null`. The condition is the same one `PublishReadReceiptAsync` already tests first (`:344-346`), so factor it into one private `bool CanPublishReadReceipt(RoomRecord room)` used by both places. No other behaviour changes: the order mark -> `PublishRoomListChangedAsync` -> optional receipt, and every returned `OpStatus`, stay.
4. **Read-state reply without LINQ or list regrowth.** `RoomPresenceService.GetRoomReadStatesAsync`: allocate `ids` (only when not aggregate) and `seqs` with `capacity: members.Count`. `ChatPresenceHandlers` reply mapper (`:106-107`): replace the `Select` spread with a plain loop into a `Guid[]` of `MemberIds.Count`, and `[.. ReadSeqs]` with a `long[]` filled by loop (same field types as the reply DTO has today: read `contracts/Nx.Contracts.Chat` for the exact types before editing; do not change the DTO). Empty/null inputs still map to `[]`.
5. **Tests (write alongside the changes; all must fail on the old code).**
   - `tests/architecture/Nx.Architecture.Tests/ChatReadPathStructureTests.cs` (new, `ChatReadPathStructureTests`):
     - `SyncRoomResult_HasNoHeadSeq`: reflection on `Nx.Abstractions` type `Nx.Abstractions.Chat.SyncRoomResult` has no property `HeadSeq`.
     - `SyncRoomDeltaAsync_ReturnsTwoItemTuple`: the return type's generic argument is a `ValueTuple<bool, IReadOnlyList<MessageRecord>>`.
     - `ChatSql_HasNoGetRoomHeadSeq`: `typeof` lookup via `Nx.Infrastructure` assembly (`Nx.Infrastructure.Persistence.Chat.ChatSql`, non-public static fields) has no field `GetRoomHeadSeq`.
     - `ChatSessionQueries_HasNoGetRoomMemberCore`: same assembly, `ChatSessionQueries` has no method `GetRoomMemberCoreAsync`.
     - `PostgresRoomStore_MemberReads_UseDeferredOpen`: read `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomStore.cs` text; the bodies of `GetRoomMemberAsync` and `ListRoomMembersAsync` (slice from each signature to the next `public async` / end) contain `OpenDeferredAsync` and do not contain `OrganizationDbSession.OpenAsync` / `.OpenAsync(`.
     - `PostgresRoomTimelineStore_SyncRoomDelta_StartsWithTheDeltaQuery`: the `SyncRoomDeltaAsync` body contains `CreateFirstCommand(ChatSql.SyncRoomDelta)` and no `CreateFirstCommand(ChatSql.GetRoomHeadSeq` (compile already fails if the constant returns; this guards the shape).
   - `tests/server/Nx.Application.Tests/RoomMarkReadPriorLookupTests.cs` (new, no Docker): compose `RoomMessagingService` via `ChatRoomServiceComposer.Create(...)` (see `RoomPresenceServiceTests.cs:36-39`) with `InMemoryChatStore` wrapped in a counting `IRoomStore` decorator (pattern: `CountingRoutingSettingsStore`, `StorageAndManagementTests.cs:494-520`; forward every `IRoomStore` method, count `GetRoomMemberAsync`). Tests: `MarkRoomRead_LargeRoom_DoesNotReadPriorMember` (room with more members than `ChatReceiptPolicy.SmallRoomMaxMembers`, assert `GetRoomMemberAsync` count 0 and `OpStatus.Ok`, list-changed push still published with the new `LastReadSeq`); `MarkRoomRead_SmallRoom_ReadsPriorOnce_AndPublishesReceiptOnlyWhenSeqAdvances` (count 1; first call publishes one receipt, repeat call with same seq publishes none; mirror the existing `RoomPresenceServiceTests` receipt cases at `:180-213`); `MarkRoomRead_NonMemberOfLargeRoom_StillReturnsResolvedNonMemberStatus` (status identical to today's `ChatDomainPolicy.ResolveNonMemberStatus(room.Kind)` result).
   - `RoomPresenceServiceTests.cs`: add `GetRoomReadStates_SmallRoom_ReturnsMemberIdsAndSeqsInMemberOrderExcludingCaller` and `GetRoomReadStates_LargeRoom_ReturnsAggregateSeqsOnly` (assert `MemberIds` empty, `ReadSeqs` count = members - 1) if equivalent assertions do not already exist; do not duplicate.
   - `tests/server/Nx.Application.Tests/ChatReadPathRoundTripIntegrationTests.cs` (new, `[Trait("Category", "Integration")]`, Docker, CI only): copy the relay/data-source setup from `ChatSendRoundTripIntegrationTests.cs:36-60` (a `PostgresRoomStore` and `PostgresRoomTimelineStore` on the relayed data source). Compare turns **relative to the already-deferred `GetRoomAsync`** so no absolute number has to be guessed: `GetRoomMember_Turns_EqualGetRoomTurns`, `ListRoomMembers_Turns_EqualGetRoomTurns`, `SyncRoomDelta_EmptyDelta_Turns_AtMostGetRoomTurns` (seed a room, warm each call once, `_relay.Reset()`, call, read `_relay.Turns`, write the values to `ITestOutputHelper`). Before this prompt the first two are one turn higher and the third one turn higher, so all three fail on old code.
6. Run the Verification commands; fix compile fallout from the tuple change in any remaining test file the compiler names inside Declared paths. A compile error in a file outside Declared paths is a blocker issue, not an ad-hoc edit.

## Constraints

- `chat-domain`/`identity-and-deployment`: every statement keeps its `organization_id` scoping and RLS pin; deferred open still pins fail-closed before any tenant query (`OrganizationDbSession.cs:10-17`). Do not touch `SqlTenantIsolationGuardTests` expectations beyond what a deleted constant requires: if a guard list names `GetRoomHeadSeq`, remove only that entry (it is outside Declared paths; if the compiler/tests demand it, raise a blocker issue).
- `csharp-aot`: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members, no reflection serializers, no `System.Security.Cryptography` in `server/`.
- Wrong fix 1: keeping `HeadSeq` "for compatibility" or leaving the tuple at three items. It is dead; delete it everywhere, and the structure tests must fail if it returns.
- Wrong fix 2: caching organization or room-member reads in memory to save turns. Authorization data must stay fresh and fail-closed; this prompt only removes round trips, it adds no cache.
- Wrong fix 3: dropping the `MarkRoomRead` prior read unconditionally. It still gates receipts in small rooms; only the provably-unneeded large-room case is skipped.
- Do not add or pin any file line-count budget in any test (owner decision: structural/behaviour tests only).
- Do not add an index or migration; do not touch `ChatDataReaderMapper.cs`, omnichannel SQL or any in-flight file.
- Stay strictly inside Declared paths; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `SyncRoomDeltaAsync` returns `(bool Limited, IReadOnlyList<MessageRecord> Messages)`; `SyncRoomResult` has no `HeadSeq`; `ChatSql.GetRoomHeadSeq` and `ChatSessionQueries.GetRoomMemberCoreAsync` no longer exist (`ChatReadPathStructureTests` methods listed in Task 5 pass).
- [ ] `PostgresRoomStore.GetRoomMemberAsync` and `ListRoomMembersAsync` contain `OpenDeferredAsync` and no `.OpenAsync(` (`ChatReadPathStructureTests.PostgresRoomStore_MemberReads_UseDeferredOpen` passes).
- [ ] `RoomMarkReadPriorLookupTests.MarkRoomRead_LargeRoom_DoesNotReadPriorMember` passes: `GetRoomMemberAsync` count is 0 for a room above the small-room limit, status `OpStatus.Ok`, list-changed push still carries the updated `LastReadSeq`.
- [ ] `RoomMarkReadPriorLookupTests.MarkRoomRead_SmallRoom_ReadsPriorOnce_AndPublishesReceiptOnlyWhenSeqAdvances` passes (count 1; one receipt on advance, none on repeat).
- [ ] Read-state tests in `RoomPresenceServiceTests` pass; `ChatPresenceHandlers.cs` no longer contains `.Select(`.
- [ ] CI-only: `ChatReadPathRoundTripIntegrationTests` three tests pass (turns of `GetRoomMemberAsync`, `ListRoomMembersAsync` equal `GetRoomAsync`; empty `SyncRoomDeltaAsync` at most `GetRoomAsync`).
- [ ] Existing `ChatReadVisibilityStoreIntegrationTests`, `ChatRoomServiceTests`, `RoomPresenceServiceTests`, `WireNamingConventionTests.RemovedUnreadFields_StayRemoved` still pass with no assertion weakened other than the removed head assertions named in Task 1.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build server/Nx.Handlers/Nx.Handlers.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
```

(Integration tests, including the edited store tests and `ChatReadPathRoundTripIntegrationTests`, need Docker and run in CI; they must compile locally.)

## Out of scope

- Batching mentions and reactions hydration into one `NpgsqlBatch` (needs in-flight `ChatDataReaderMapper.cs`).
- A combined room+membership access probe (would need a new persistence port because `IRoomStore` is at the 9-method cap pinned by `ChatPersistenceStructureTests.ChatPersistencePorts_StaySegregated`) and caching the active-caller or organization lookup.
- Any new index or `SyncRooms` SQL change (migrations are owned by an in-flight PR), all Omnichannel/inbox SQL, any wire contract or client change, and any line-count budget.
