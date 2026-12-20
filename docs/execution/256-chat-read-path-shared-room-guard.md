# 256 — Route the chat read path (room sync, history, typing, read states) through the shared `CallerRoomAccessGuard`

> **Coordinator decisions (binding):**
> - Nx is in the dev phase: `WireProtocol.Version` stays 1; this prompt changes no wire contract, no packet, no SQL and no migration (the latest applied migration is 0021 and must not be touched).
> - Never rebase: merge `origin/master` into the branch. Branch name: `refactor/256-chat-read-path-shared-room-guard`.
> - The executor has no Docker: run only the `.csproj` commands below; none of them needs Testcontainers. State in the PR body that no Testcontainers test was run.
> - Never skip, weaken or delete a test. Never add a per-file line-count pin or cap (owner decision, prompt 215): the design is locked only by the structural tests below.
> - Never write the abbreviation "Org" (write "Organization"). No `Nx` prefix on new C# type names.

> **Type:** refactor
> **Scope:** `server/chat` (Application read path: room sync, history, typing, read states)
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Application/Chat/RoomSyncService.cs`
> - `server/Nx.Application/Chat/RoomPresenceService.cs`
> - `tests/server/Nx.Application.Tests/ChatReadPathGuardTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/ChatReadPathGuardStructureTests.cs` (new)

## Context

`CallerRoomAccessGuard` (`server/Nx.Application/Chat/CallerRoomAccessGuard.cs`) is the single place that resolves the active caller, the room and the caller's membership (active caller, then `GetRoomAsync`, then `GetRoomMemberAsync`, all scoped by `context.OrganizationId`). Prompt-era work already moved `RoomModerationService`, `RoomBoardService`, `RoomMessageActionService`, `RoomReactionService`, `RoomPreferenceService` and `StorageService` onto it, and `RoomModerationGuardStructureTests` forbids the inline sequence there. The chat read path was left behind: `RoomSyncService` (room delta sync, keyset history) and `RoomPresenceService` (typing, read states) each re-implement the same three-step sequence inline, so the non-member mapping (`ChatDomainPolicy.ResolveNonMemberStatus`) and the fail-closed ordering exist in four more copies. This is a DDD/SOLID duplication finding: a membership rule inlined in services instead of the one shared guard. This prompt deletes the four copies, keeps every observable status and query count (one `GetMemberAsync`, one `GetRoomAsync`, one `GetRoomMemberAsync` per call, all organization-scoped), and locks the result with a behaviour test and a structural test that fails if an inline copy returns.

## Findings

- Verified: the guard's full contract: `RequireActiveCallerAsync` (`CallerRoomAccessGuard.cs:33-47`), `RequireRoomActorAsync` (`:53-90`) and `RequireRoomMemberAsync(memberDirectory, roomStore, context, roomId, requireActiveRoom = false, ct)` (`:92-119`), which maps a missing membership to `ChatDomainPolicy.ResolveNonMemberStatus(room.Kind)` (`:108-111`). Empty `OrganizationId` or `MemberId` returns `OpStatus.Unauthorized` (`:60-63`); empty `RoomId` returns `OpStatus.Invalid` (`:65-68`); inactive or missing caller returns `OpStatus.Forbidden` (`:73-76`); missing room returns `OpStatus.NotFound` (`:81-84`).
- Verified: `RoomSyncService.SyncRoomAsync` inlines `roomId.IsEmpty` then `Invalid` (`RoomSyncService.cs:96-100`), `GetActiveCallerAsync` then `Forbidden` (`:102-107`), `GetRoomAsync` then `NotFound` (`:109-113`), `GetRoomMemberAsync` then `ResolveNonMemberStatus` (`:115-121`); `GetRoomHistoryAsync` repeats the same sequence at `:153-178`; `SyncRoomsAsync` calls `GetActiveCallerAsync` directly at `:57-61`.
- Verified: `RoomPresenceService.AuthorizeAsync` (`RoomPresenceService.cs:120-150`) is a private copy of the same sequence (`GetActiveCallerAsync` at `:131`, `GetRoomAsync` at `:138`, `GetRoomMemberAsync` at `:144`, `ResolveNonMemberStatus` at `:148`); its two callers are `SetTypingAsync` (`:56`) and `GetRoomReadStatesAsync` (`:84`).
- Verified: the already-migrated precedent and its lock: `tests/architecture/Nx.Architecture.Tests/RoomModerationGuardStructureTests.cs:18-27` (source of `RoomModerationService.cs` must not contain `RequireActiveCallerAsync(` or `GetRoomAsync(`) and `:40-46` (the guard contains exactly one `GetRoomAsync(` and one `GetRoomMemberAsync(`). The read path has no equivalent lock.
- Verified: existing behaviour tests that must keep passing unchanged: `tests/server/Nx.Application.Tests/ChatReadVisibilityTests.cs:177-179` (public-room non-member gets `OpStatus.Forbidden`, private-room non-member gets `OpStatus.NotFound` for `SyncRoomAsync` and `GetRoomHistoryAsync`), `tests/server/Nx.Application.Tests/RoomPresenceServiceTests.cs:89-97` (`SetTyping_EmptyRoomId_ReturnsInvalid`) and the rest of that class.
- Verified: the only status that differs between the inline copies and the guard is the input-validation edge where `RequestContext.OrganizationId` or `MemberId` is empty: inline code returns `Forbidden` (via `GetActiveCallerAsync` returning null, `OrganizationMemberValidator.cs:22-30`), the guard returns `Unauthorized`. Handlers already answer `Unauthorized` for anonymous connections before the service is reached (`tests/server/Nx.Host.Tests/ChatHandlerUnauthorizedReplyTests.cs`), so this edge is unreachable over the wire and aligning it with the guard is intended. The same ordering applies to an empty `RoomId` combined with an empty member id (guard checks the context first). No existing test asserts `Forbidden` for an empty context on these two services (grep of `RoomPresenceServiceTests.cs` and `ChatReadVisibilityTests.cs` for `MemberId.Empty` / `OrganizationId.Empty` found none).
- Verified: test infrastructure available in `tests/server/Nx.Application.Tests`: NSubstitute (`Nx.Application.Tests.csproj:14`), `ChatRoomServiceComposer.Create(...)` (`ChatRoomServiceComposer.cs:19-40`, builds `RoomSyncService sync = new(chatStore, chatStore, memberDirectory, realtime, time)` and `RoomPresenceService roomPresence = new(chatStore, memberDirectory, organizations, presence)`), `InMemoryChatStore`, `InMemoryIdentityStore`, and the seeding pattern `SeedRoomAsync` / `SeedMember` / `Context` in `RoomPresenceServiceTests.cs` and `RoomMarkReadPriorLookupTests.cs` (`SeedRoomAsync` at `:96`). `RoomMarkReadPriorLookupTests.cs:233-263` shows the project's counting-wrapper style for `IRoomStore`.
- Suspected: none. (`RoomMembershipService.cs:130-144` and `:206-220` also inline the sequence, but they are membership mutation paths and are out of scope.)

## Tasks

1. `server/Nx.Application/Chat/RoomSyncService.cs`:
   - In `SyncRoomsAsync`, replace the `OrganizationMemberValidator.GetActiveCallerAsync` block with `(OpStatus callerStatus, MemberRecord? _) = await CallerRoomAccessGuard.RequireActiveCallerAsync(_memberDirectory, context, ct).ConfigureAwait(false);` and return `new SyncRoomsResult { Status = callerStatus }` when `callerStatus != OpStatus.Ok`.
   - In `SyncRoomAsync` and `GetRoomHistoryAsync`, delete the inline caller/room/membership sequence and replace it with one call: `RoomAccessCheck access = await CallerRoomAccessGuard.RequireRoomMemberAsync(_memberDirectory, _roomStore, context, roomId, ct: ct).ConfigureAwait(false);` followed by `if (!access.IsOk) { return new SyncRoomResult { Status = access.Status }; }` (and the `GetRoomHistoryResult` equivalent). Then read `access.Membership!` for `ChatDomainPolicy.FilterVisibleMessages(...)`. Keep the existing `Math.Max(0L, sinceModSeq)`, `beforeRoomSeq <= 0 ? long.MaxValue : beforeRoomSeq`, `ClampPageLimit`, `SanitizeRecalledMessages` and `FilterVisibleMessages` logic exactly as is. Remove the `_roomStore`-only usings that become unused, but keep the `_roomStore` field (it is passed to the guard).
   - Remove the now-redundant `roomId.IsEmpty` early return in the two methods: the guard returns `OpStatus.Invalid` for an empty room id (`CallerRoomAccessGuard.cs:65-68`).
2. `server/Nx.Application/Chat/RoomPresenceService.cs`: delete the private `AuthorizeAsync` method (`:120-150`). In `SetTypingAsync` and `GetRoomReadStatesAsync` call `CallerRoomAccessGuard.RequireRoomMemberAsync(_memberDirectory, _roomStore, context, roomId, ct: ct)` and use `access.Status` / `access.Room`. Keep the typing gates (`ArchivedAt`, `ChatReceiptPolicy.CanFanOutTyping`), `ReceiptsEnabledAsync`, the aggregate/small-room read-state projection and the fail-closed no-organization-store behaviour unchanged. Do not move `ReceiptsEnabledAsync`.
3. New behaviour test `tests/server/Nx.Application.Tests/ChatReadPathGuardTests.cs` (class `ChatReadPathGuardTests`, header and style as in `RoomPresenceServiceTests.cs`; wrap `InMemoryChatStore` with an NSubstitute `IRoomStore` that forwards `GetRoomAsync`, `GetRoomMemberAsync` and `ListRoomMembersAsync` to the in-memory store so calls can be counted with `Received`). Required tests:
   - `SyncRoom_Member_LoadsRoomAndMembershipExactlyOnce`: `Received(1).GetRoomAsync(organization, room, ...)` and `Received(1).GetRoomMemberAsync(organization, room, caller, ...)`; `Status == OpStatus.Ok`.
   - `GetRoomHistory_Member_LoadsRoomAndMembershipExactlyOnce`: same assertions.
   - `SetTyping_Member_LoadsRoomAndMembershipExactlyOnce` and `GetRoomReadStates_Member_LoadsRoomAndMembershipExactlyOnce`: same assertions (the read-states test additionally asserts `Received(1).ListRoomMembersAsync(...)`).
   - `ReadPath_PrivateRoomNonMember_ReturnsNotFound_PublicRoomNonMember_ReturnsForbidden` (theory or two facts over the four operations): asserts `OpStatus.NotFound` for a private channel and `OpStatus.Forbidden` for a public channel, matching `ChatDomainPolicy.ResolveNonMemberStatus`.
   - `ReadPath_UnknownRoom_ReturnsNotFound` and `ReadPath_EmptyRoomId_ReturnsInvalid` for the four operations.
   - `ReadPath_InactiveCaller_ReturnsForbidden_AndNeverLoadsTheRoom`: seed the caller with a non-`Active` `MemberStatus`; assert `OpStatus.Forbidden` and `DidNotReceive().GetRoomAsync(...)`.
   - `ReadPath_EmptyContext_ReturnsUnauthorized` for the four operations and `SyncRoomsAsync` (pins the intended edge alignment from the Findings).
   - `ReadPath_CrossOrganizationRoom_ReturnsNotFound`: a room that exists only in organization A, requested with a context bound to organization B, returns `OpStatus.NotFound` and `DidNotReceive()` any store call carrying organization A's id.
4. New structural test `tests/architecture/Nx.Architecture.Tests/ChatReadPathGuardStructureTests.cs` (class `ChatReadPathGuardStructureTests`, same `ChatSource(file)` helper style as `RoomModerationGuardStructureTests.cs:14-15`, reading from `RepositoryLayout.Root`). Required tests, each of which must fail if an inline copy returns:
   - `RoomSyncService_DoesNotRunTheGuardSequenceItself` and `RoomPresenceService_DoesNotRunTheGuardSequenceItself`: source contains none of `GetRoomAsync(`, `GetRoomMemberAsync(`, `GetActiveCallerAsync(`, `ResolveNonMemberStatus(`.
   - `RoomPresenceService_HasNoPrivateAuthorizeMethod`: source does not contain `AuthorizeAsync(`.
   - `ReadPathServices_ResolveAccessThroughTheSharedGuard`: `RoomSyncService.cs` contains `RequireRoomMemberAsync(` and `RequireActiveCallerAsync(`; `RoomPresenceService.cs` contains `RequireRoomMemberAsync(`.
   Do not assert any file length.
5. Run the four verification commands below; fix only issues inside the declared paths.

## Constraints

- Every store call stays scoped by `context.OrganizationId` (`identity-and-deployment`, `do-not-do`): the guard already passes it to `GetMemberAsync`, `GetRoomAsync` and `GetRoomMemberAsync`; do not add any lookup that omits it. The cross-organization test in Task 3 is mandatory.
- Do not touch `server/Nx.Application/Chat/CallerRoomAccessGuard.cs` or `OrganizationMemberValidator.cs`; the guard is shared by six other services and is covered by `RoomActorGuardTests`.
- Do not change `IRoomSyncService`, `IRoomPresenceService`, handlers, wire contracts, the golden wire manifest, SQL or migrations (`nalix-core`, `chat-domain`).
- Keep room_seq ordering, `client_msg_id` dedupe and the visibility filters (`SanitizeRecalledMessages`, `FilterVisibleMessages`) exactly as they are (`chat-domain`); this prompt must not alter any sync/ack semantics.
- C# 14 / AOT discipline (`csharp-aot`): 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`); keep these two files' existing `_field` style and do not mass-rename. No `System.Security.Cryptography`, no reflection.
- The plausible wrong fix: extending `CallerRoomAccessGuard` with a new overload or a presence-specific method, or hiding the sequence behind a new private helper in each service. That keeps the duplication; the services must call the existing `RequireRoomMemberAsync` / `RequireActiveCallerAsync` directly.
- Also wrong: keeping the empty-context `Forbidden` by mapping the guard's `Unauthorized` back in each service; that re-creates per-service status logic. Accept the guard's `Unauthorized` and pin it with the test.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `RoomSyncService.cs` and `RoomPresenceService.cs` contain none of `GetRoomAsync(`, `GetRoomMemberAsync(`, `GetActiveCallerAsync(`, `ResolveNonMemberStatus(`, and `RoomPresenceService.cs` has no `AuthorizeAsync(` (asserted by `ChatReadPathGuardStructureTests`).
- [ ] `ChatReadPathGuardStructureTests.ReadPathServices_ResolveAccessThroughTheSharedGuard` passes and fails if `RequireRoomMemberAsync(` is removed from either service.
- [ ] `ChatReadPathGuardTests.SyncRoom_Member_LoadsRoomAndMembershipExactlyOnce`, `GetRoomHistory_Member_LoadsRoomAndMembershipExactlyOnce`, `SetTyping_Member_LoadsRoomAndMembershipExactlyOnce` and `GetRoomReadStates_Member_LoadsRoomAndMembershipExactlyOnce` pass: exactly one `GetRoomAsync` and one `GetRoomMemberAsync` per call.
- [ ] Non-member mapping preserved: private channel gives `OpStatus.NotFound`, public channel gives `OpStatus.Forbidden`, unknown room gives `OpStatus.NotFound`, empty `RoomId` gives `OpStatus.Invalid`, inactive caller gives `OpStatus.Forbidden` with zero `GetRoomAsync` calls, cross-organization room gives `OpStatus.NotFound` with zero organization-A store calls.
- [ ] Empty `OrganizationId` or `MemberId` in the `RequestContext` yields `OpStatus.Unauthorized` from `SyncRoomsAsync`, `SyncRoomAsync`, `GetRoomHistoryAsync`, `SetTypingAsync` and `GetRoomReadStatesAsync` (`ChatReadPathGuardTests.ReadPath_EmptyContext_ReturnsUnauthorized`); this is the one intended status change and is stated in the PR body.
- [ ] Unchanged and still green: `ChatReadVisibilityTests`, `RoomPresenceServiceTests`, `RoomMarkReadPriorLookupTests`, `RoomActorGuardTests`, `RoomModerationGuardStructureTests`.
- [ ] All `Verification` build and test commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~ChatReadPathGuardTests|FullyQualifiedName~ChatReadVisibilityTests|FullyQualifiedName~RoomPresenceServiceTests|FullyQualifiedName~RoomMarkReadPriorLookupTests|FullyQualifiedName~RoomActorGuardTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~ChatHandlerUnauthorizedReplyTests"
```

## Out of scope

- `RoomMembershipService` (`RoomMembershipService.cs:130-144`, `:206-220`) and `RoomInvitationService` inline membership lookups: separate mutation-path prompt.
- `RoomMessagingService.MarkRoomReadAsync` (it deliberately runs the guard steps conditionally to skip the prior-membership read for large rooms, pinned by `RoomMarkReadPriorLookupTests`); do not fold it into the guard.
- Caching `ChatReceiptsEnabled` per organization for typing (`RoomPresenceService.ReceiptsEnabledAsync`), SQL changes, new packets, client changes, and any change to the guard itself.
