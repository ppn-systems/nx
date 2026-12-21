# 316 — Pin message uses the shared room-access guard (one lookup), lock typing and pin access to it

> **Type:** refactor
> **Scope:** `server/chat` (`RoomPreferenceService`, chat composition), `tests/server`, `tests/architecture`
> **Depends on:** 273, 285, 287 (merged); 313 (in flight, omnichannel and Zalo only) and 315 (in flight, ui media storage) touch none of these paths
> **Declared paths:**
> - `server/Nx.Application/Chat/RoomPreferenceService.cs`
> - `server/Nx.Host/Composition/ChatComposition.cs`
> - `tests/server/Nx.Application.Tests/ChatRoomServiceComposer.cs`
> - `tests/server/Nx.Application.Tests/PinMessageAccessGuardTests.cs`
> - `tests/server/Nx.Application.Tests/RoomAccessLookupCountTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/RoomAccessSingleLookupStructureTests.cs`

## Context

The coordinator backlog for chat hot paths listed four items. Verification against current master shows three are already done, so this prompt carries only the one real leftover: `RoomPreferenceService.SetMessagePinnedAsync` still hand-rolls the room-access check (active caller, then `GetRoomAsync`, then `GetRoomMemberAsync` = 3 store turns) instead of using `CallerRoomAccessGuard` (2 turns: member directory plus one `GetRoomWithMembership` join). It is the last mutation path with that inline copy, and the architecture allow-list still exempts `RoomPreferenceService.cs` because of it. Tenancy stays fail-closed (`organization_id` in every query, `AGENTS.md`). No cache is added: see Findings.

## Findings

- Verified, item 1 (SetTyping lookups) is already minimal: `RoomPresenceService.SetTypingAsync` calls `CallerRoomAccessGuard.RequireRoomMemberAsync` once (`RoomPresenceService.cs:55-57`), which is one member-directory read plus one `GetRoomWithMembership` join (`CallerRoomAccessGuard.cs:75-89`); the receipts setting goes through `ChatReceiptsSettingCache` (30 s TTL, generation-guarded invalidation, unknown organization not cached: `ChatReceiptsSettingCache.cs:19-77`; used `RoomPresenceService.cs:80,133-146`). Existing tests pin it: `RoomAccessLookupCountTests.RequireRoomMember_Member_UsesOneRoomWithMembershipLookup` (`:50-61`), `...InactiveCaller_DoesNotTouchRoomStore` (`:99-109`), `ChatReceiptsSettingCacheTests`, `TypingHotPathStructureTests`. DROPPED.
- Verified, item 2 (receipts cache in `PublishReadReceiptAsync`) is already done: `RoomMessagingService.cs:435-445` is guarded by `CanPublishReadReceipt`, and `TypingHotPathStructureTests.RoomMessagingService_ReadsReceiptsSettingOnlyThroughTheCacheOrOneFallbackCall` and `ChatComposition_PassesTheReceiptsCacheToMessaging` (`TypingHotPathStructureTests.cs:23-46`) lock it. DROPPED.
- Verified, item 4 (`PostgresMessagePinStore` deferred open and batch) is already done by prompt 287: `PostgresMessagePinStore.cs:34-90` uses `OpenDeferredAsync`, `AllocateNextRoomSeqFirstAsync` and one `NpgsqlBatch`; `ChatMutationRoundTripIntegrationTests` pins the turn counts (`:212-270`). DROPPED.
- Verified, why a per-(organization, room, member) typing access cache is NOT proposed: the only status checks per keystroke are two cheap indexed reads, and a cache would have to be invalidated on every membership removal, leave, ban, archive and member disable path (`RoomMembershipService.LeaveRoomAsync`, `RoomModerationService`, member status changes in identity) so that a removed member keeps no typing access; one missed path is a tenancy-adjacent leak. The owner prefers no bespoke caches beyond what exists (memory: prefer standard over custom). DROPPED, see Out of scope.
- Verified, item 3 (inline access copies), what is left: `RoomPreferenceService.cs:195-211` calls `RequireActiveCallerAsync`, then `_roomStore.GetRoomAsync` (`:203`), then `_roomStore.GetRoomMemberAsync` (`:209`), then `RoomAuthorizer.CanPinMessages(permissions, role, room, membership)` (`:210`; returns false when membership is null, `RoomAuthorizer.cs:197-205`). Those two `_roomStore` calls are the only uses of the `_roomStore` field in this file (`RoomPreferenceService.cs:27,55,203,209`).
- Verified, the other allow-listed files are legitimate and stay: `RoomMembershipService.JoinPublicChannelAsync` needs the room of a non-member (`GetRoomAsync` at `RoomMembershipService.cs:81`, pinned by `ChatMutationPathGuardTests.JoinPublicChannel_Caller_LoadsRoomOnce_AndNeverReadsMembership`); `RoomInvitationService.cs:103` and `RoomModerationService.cs:107,163` look up the TARGET member's membership, not the caller's. Their other paths already use the guard (`RoomMembershipService.cs:132,200`, `RoomInvitationService.cs:75,149`, `RoomModerationService.cs:71,394`).
- Verified, status equivalence: `RequireRoomActorAsync` returns Unauthorized for an empty organization or member (same as `RequireActiveCallerAsync`), Forbidden for an inactive caller (`CallerRoomAccessGuard.cs:47-56`), NotFound when the room is missing in this organization (`:84-86`), and `Membership` null for a non-member, which `CanPinMessages` already turns into Forbidden. Behaviour is unchanged; only 3 store turns become 2.
- Verified, constructor callers of `RoomPreferenceService`: `ChatComposition.cs:66` and `tests/server/Nx.Application.Tests/ChatRoomServiceComposer.cs:34` (no other `new RoomPreferenceService` exists).
- Suspected: none.

## Tasks

1. `RoomPreferenceService.cs`: in `SetMessagePinnedAsync` replace the `RequireActiveCallerAsync` + `GetRoomAsync` + `GetRoomMemberAsync` block (`:195-211`) with `RoomAccessCheck actor = await CallerRoomAccessGuard.RequireRoomActorAsync(_memberDirectory, _roomAccessStore, context, roomId, ct).ConfigureAwait(false);` then `if (!actor.IsOk) return actor.Status;` then `if (!RoomAuthorizer.CanPinMessages(context.Permissions, context.Role, actor.Room!, actor.Membership)) return OpStatus.Forbidden;`. Keep the existing `roomId.IsEmpty || messageId.IsEmpty` Invalid check first. Remove the now unused `IRoomStore _roomStore` field, its constructor parameter (first parameter) and its `ThrowIfNull`; add `ArgumentNullException.ThrowIfNull(roomAccessStore);`. Remove unused usings.
2. `ChatComposition.cs:66` and `ChatRoomServiceComposer.cs:34`: drop the first constructor argument (`stores.Rooms` / first `chatStore`) accordingly.
3. New `tests/server/Nx.Application.Tests/PinMessageAccessGuardTests.cs` (copy the `SeedRoom`, `SeedMember`, `Context` helpers and the NSubstitute forwarding to `InMemoryChatStore` from `ChatMutationPathGuardTests.cs:30-70,200+`; use `Substitute.For<IRoomAccessStore>()` forwarding to the in-memory store plus a substitute `IMessagePinStore` returning a `MessageRecord`, and a no-op chat notifier from the existing doubles):
   - `PinMessage_Member_UsesOneRoomWithMembershipLookup_AndNeverReadsRoomOrMembershipSeparately`: member with `ChatMessagePin` permission in a room; `Received(1)` on `GetRoomWithMembershipAsync(_organization, room, caller)`; the service has no `IRoomStore`, so assert via the constructor shape in task 5 instead of a room-store mock.
   - `PinMessage_NonMemberPublicRoom_ReturnsForbiddenAndNeverCallsPinStore`, `PinMessage_UnknownRoom_ReturnsNotFound`, `PinMessage_InactiveCaller_ReturnsForbiddenWithoutAccessLookup` (`DidNotReceive` on `GetRoomWithMembershipAsync`), `PinMessage_CrossOrganizationRoom_ReturnsNotFound` (caller in organization B, room in A; the lookup receives organization B).
   - Removed-member access (no stale grants, nothing cached): `PinMessage_AfterLeavingRoom_IsNotAllowed` (member leaves through `RoomMembershipService.LeaveRoomAsync` or `_chat.LeaveRoomAsync`, then pin returns `NotFound` for a private room and `Forbidden` for a public room, pin store `DidNotReceive`), and `SetTyping_AfterLeavingRoom_IsNotAllowedAndPublishesNothing` (same flow on `RoomPresenceService.SetTypingAsync`, notifier `DidNotReceive`).
4. `RoomAccessLookupCountTests.cs`: add `SetTyping_Member_DoesNotReadSeparateRoomOrMembership` asserting one `SetTypingAsync` yields `GetRoomWithMembershipCalls == 1` and `GetRoomCalls == 0 && GetRoomMemberCalls == 0` (extends the existing `AssertCounts(1, 0, 0)` pattern at `:50-61`; keep every existing test).
5. `RoomAccessSingleLookupStructureTests.cs`: remove `"RoomPreferenceService.cs"` from `s_inlineLookupAllowList` (`:19-24`); add `RoomPreferenceService_HasNoRoomStoreAndNoInlineAccessLookups`: the type has no constructor parameter of type `IRoomStore` (reflection on `typeof(RoomPreferenceService).GetConstructors()`), and its source contains `RequireRoomActorAsync` and none of `GetRoomAsync(`, `GetRoomMemberAsync(`, `IRoomStore`. Add `AllowListedServices_OnlyCallTheirLegitimateInlineLookup`: `RoomMembershipService.cs` contains no `GetRoomMemberAsync(`; `RoomInvitationService.cs` and `RoomModerationService.cs` contain no `GetRoomAsync(` (each is allowed only its target-member lookup, so a caller-access copy cannot return). Do not add any line-count assertion.
6. Do not edit `CallerRoomAccessGuard.cs`, `ChatReceiptsSettingCache.cs`, `RoomPresenceService.cs`, any Postgres store, SQL, migration, contract or manifest.

## Constraints

- `do-not-do`, `chat-domain`, `csharp-aot`, `testing`, `review-gates`: 2-line PPN Systems Apache-2.0 header on the new file, explicit types (no `var`), `ConfigureAwait(false)` in production code and `.ConfigureAwait(true)` in tests as the neighbouring tests do, no `Nx`-prefixed type names, never abbreviate Organization, warnings are errors.
- Plausible wrong fix: adding a typing-access cache or relaxing `RequireRoomActorAsync` to skip the active-caller check. Rejected: a removed or disabled member must lose access on the next call, which only a live lookup guarantees without a new invalidation surface.
- Another wrong fix: moving the pin authorization into `RequireRoomMemberAsync`. Admin and Owner may pin without a room membership row (`CanPinMessages` is evaluated by `RoomAuthorizer`), so use `RequireRoomActorAsync` and keep the authorizer call.
- Never weaken or skip existing tests (`MutationPathGuard`, `RoomActorGuard`, `ChatReadPathGuard`). Wire contracts, `WireProtocol.Version` (1), migrations (latest 0023) and the golden manifest are untouched.
- Executors have no Docker: only the DB-free test projects below must run locally; Testcontainers suites run in CI.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `IRoomPreferenceService.SetMessagePinnedAsync` for a room member with `ChatMessagePin` permission returns `OpStatus.Ok` and performs exactly one `IRoomAccessStore.GetRoomWithMembershipAsync` call (test `PinMessage_Member_UsesOneRoomWithMembershipLookup_AndNeverReadsRoomOrMembershipSeparately`).
- [ ] The same call for a non-member of a public room returns `OpStatus.Forbidden`, for an unknown room `OpStatus.NotFound`, for an inactive caller `OpStatus.Forbidden` with zero room lookups, and for a caller of organization B against a room of organization A `OpStatus.NotFound`; `IMessagePinStore.SetMessagePinnedAsync` is never called in these four cases.
- [ ] After a member leaves a room, `SetMessagePinnedAsync` returns `NotFound` (private) or `Forbidden` (public) and `RoomPresenceService.SetTypingAsync` returns the same status and publishes no typing signal (`PinMessage_AfterLeavingRoom_IsNotAllowed`, `SetTyping_AfterLeavingRoom_IsNotAllowedAndPublishesNothing`).
- [ ] `RoomAccessLookupCountTests.SetTyping_Member_DoesNotReadSeparateRoomOrMembership` passes with counts (1, 0, 0).
- [ ] `RoomAccessSingleLookupStructureTests.RoomPreferenceService_HasNoRoomStoreAndNoInlineAccessLookups` and `AllowListedServices_OnlyCallTheirLegitimateInlineLookup` pass, and `OtherChatServices_DoNotCallTheTwoLookupsInline` passes with `RoomPreferenceService.cs` no longer allow-listed (re-adding an inline `GetRoomAsync(` or `GetRoomMemberAsync(` to it fails the build of tests).
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)` and no failed tests.

## Verification

```pwsh
# Run sequentially — never in parallel, target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~PinMessageAccessGuardTests|FullyQualifiedName~RoomAccessLookupCountTests|FullyQualifiedName~ChatMutationPathGuardTests|FullyQualifiedName~RoomActorGuardTests|FullyQualifiedName~ChatReadPathGuardTests|FullyQualifiedName~ChatReceiptsSettingCacheTests|FullyQualifiedName~RoomPresenceServiceTests"
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- A per-(organization, room, member) typing access cache (dropped, see Findings), any change to `ChatReceiptsSettingCache`, `RoomPresenceService` or `RoomMessagingService` (items 1 and 2 already done).
- `PostgresMessagePinStore` and any other Postgres store (item 4 already done by 287); SQL, schema, migrations, wire contracts, golden manifest.
- Omnichannel, satellites, `ui/`, `wasm/` (prompts 313 and 315 own them); `JoinPublicChannelAsync` room-only lookup; target-member lookups in invitation and moderation.
