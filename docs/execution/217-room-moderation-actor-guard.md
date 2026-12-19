# 217 — Collapse RoomModerationService's repeated caller/room/membership guard into one CallerRoomAccessGuard step

> **Type:** refactor
> **Scope:** `server/chat` (Application layer) plus tests
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Application/Chat/CallerRoomAccessGuard.cs`
> - `server/Nx.Application/Chat/RoomModerationService.cs`
> - `server/Nx.Application/Nx.Application.csproj`
> - `tests/server/Nx.Application.Tests/RoomActorGuardTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/RoomModerationGuardStructureTests.cs` (new)

## Context

`RoomModerationService` (`server/Nx.Application/Chat/RoomModerationService.cs`, 394 lines) repeats the same four-step skeleton in five of its six public methods: `RequireActiveCallerAsync`, then `GetRoomAsync` (-> `NotFound`), then `GetRoomMemberAsync` for the caller, then a `RoomAuthorizer.Can*` call (-> `Forbidden`). An internal shared guard already exists (`CallerRoomAccessGuard`, used by `RoomBoardService`, `RoomMessageActionService`, `RoomReactionService`, `RoomPreferenceService`, `StorageService`), so the fix is to extend that guard, not to invent a new helper type. The guard's `RequireRoomMemberAsync` cannot be used as-is by moderation: it rejects non-members (`ResolveNonMemberStatus`), but moderation must let a non-member organization Admin/Owner through to `RoomAuthorizer` (e.g. `CanDeleteRoom` and `CanManageRoomSettings` accept `callerRole is Admin or Owner` with `callerMembership` null). This prompt adds a "resolve actor, tolerate non-membership" step to the same guard, makes `RequireRoomMemberAsync` build on it, and moves moderation onto it. Behaviour and `OpStatus` codes stay identical. Per owner decision, no line-count tests; design is locked structurally.

## Findings

- Verified: the repeated skeleton appears in `RemoveRoomMemberAsync` (`RoomModerationService.cs:95-119`), `SetRoomMemberRoleAsync` (`:152-181`), `UpdateRoomProfileAsync` (`:214-232`), `UpdateRoomManagementAsync` (`:280-298`), `DeleteRoomAsync` (`:331-349`). `ListRoomMembersAsync` (`:68-74`) already uses `RequireRoomMemberAsync` and must not change.
- Verified: each method validates its arguments first (`Invalid`) and only then runs the guard sequence; e.g. `:90-93`, `:147-150`, `:209-212`, `:273-278`, `:326-329`. This ordering must be preserved (argument validation before any store call).
- Verified: the exact status mapping of the skeleton: empty organization/member id -> `Unauthorized`, inactive or missing caller -> `Forbidden` (`CallerRoomAccessGuard.cs:38-46`), room missing -> `NotFound` (`RoomModerationService.cs:103-107`), caller membership may be `null` and is passed to `RoomAuthorizer` as nullable (`RoomAuthorizer.CanEditRoomProfile`/`CanManageRoomSettings`/`CanRemoveMember`/`CanSetMemberRole`/`CanDeleteRoom` all take `RoomMemberRecord? ` for the caller: `server/Nx.Domain/Chat/RoomAuthorizer.cs:163-166,184-187,268-273,300-305,323-326`).
- Verified: `RemoveRoomMemberAsync` and `SetRoomMemberRoleAsync` additionally load the target membership (`:110`, `:172`) after the caller membership, and return `NotFound` if it is null. `SetRoomMemberRoleAsync` returns `Invalid` for `room.Kind == RoomKind.Direct` between the room load and the membership loads (`:166-169`); keep that exact position (after the guard, before the target lookup).
- Verified: `CallerRoomAccessGuard.RequireRoomMemberAsync` (`CallerRoomAccessGuard.cs:49-97`) is `internal`, returns `RoomAccessCheck(Status, Caller, Room, Membership)` and already carries the room and membership; it contains its own copy of active-caller + `GetRoomAsync` + `GetRoomMemberAsync`.
- Verified: `Nx.Application` has no `InternalsVisibleTo` (`server/Nx.Application/Nx.Application.csproj:1-13`); the Infrastructure project shows the pattern (`server/Nx.Infrastructure/Nx.Infrastructure.csproj:4`). `Nx.Application.Tests` references `Nx.Application` (`tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj:27`).
- Verified: existing moderation behaviour is covered through `ChatTestServices`/`ChatRoomServiceComposer.cs:33` (e.g. `OrganizationUnitManagedRoomTests.cs:67`, `MentionSendPathTests.cs:77`, `StorageAndManagementTests.cs:325`); these must pass unmodified.
- Suspected: none. (Other files in `server/Nx.Application/Chat/` are not in-flight; none of the five declared files is in the in-flight list.)

## Tasks

1. `server/Nx.Application/Nx.Application.csproj`: add `<ItemGroup><InternalsVisibleTo Include="Nx.Application.Tests" /></ItemGroup>` (same shape as `Nx.Infrastructure.csproj:3-5`) so the internal guard can be unit tested.
2. `server/Nx.Application/Chat/CallerRoomAccessGuard.cs`: add `public static async Task<RoomAccessCheck> RequireRoomActorAsync(IMemberDirectoryReader memberDirectory, IRoomStore roomStore, RequestContext context, RoomId roomId, CancellationToken ct = default)` with this exact status sequence: empty organization or member id -> `Unauthorized`; empty `roomId` -> `Invalid`; inactive/missing caller -> `Forbidden`; room missing -> `NotFound` (Caller set, Room null); otherwise `OpStatus.Ok` with `Caller`, `Room`, and `Membership` (possibly `null`; do NOT map null membership to a status). Then rewrite `RequireRoomMemberAsync` as a thin layer: call `RequireRoomActorAsync`; if not ok return it unchanged; if `Membership is null` return `new RoomAccessCheck(ChatDomainPolicy.ResolveNonMemberStatus(room.Kind), caller, room, null)`; keep the `requireActiveRoom && room.ArchivedAt is not null` -> `Forbidden` branch. Its signature, statuses, and call order (caller lookup, room lookup, caller membership lookup) must remain identical so all existing callers are untouched. After this change `GetRoomAsync(` and `GetRoomMemberAsync(` each appear exactly once in the file.
3. `server/Nx.Application/Chat/RoomModerationService.cs`: add one private helper `Task<RoomAccessCheck> ResolveActorAsync(RequestContext context, RoomId roomId, CancellationToken ct)` that calls `CallerRoomAccessGuard.RequireRoomActorAsync(_memberDirectory, _roomStore, context, roomId, ct)`. In `RemoveRoomMemberAsync`, `SetRoomMemberRoleAsync`, `UpdateRoomProfileAsync`, `UpdateRoomManagementAsync`, `DeleteRoomAsync` replace the `RequireActiveCallerAsync` + `GetRoomAsync` + caller `GetRoomMemberAsync` lines with `RoomAccessCheck access = await this.ResolveActorAsync(...)`; `if (!access.IsOk) { return access.Status; }`; then `RoomRecord room = access.Room!;` and `RoomMemberRecord? callerMembership = access.Membership;`. Keep: argument validation first, the `RoomKind.Direct` -> `Invalid` check in `SetRoomMemberRoleAsync`, target-membership lookups (the only remaining `_roomStore.GetRoomMemberAsync` calls, both with `targetMemberId`), every `RoomAuthorizer.Can*` call and its argument list, store calls, notifications, and the managed-room/avatar checks in `UpdateRoomProfileAsync`, byte for byte. Remove now-unused usings only if the compiler/analyzers flag them. Leave `ListRoomMembersAsync` and `NotifyRoomMembersMetadataUpdatedAsync` untouched. Do not change the constructor.
4. `tests/server/Nx.Application.Tests/RoomActorGuardTests.cs` (new, namespace `Nx.Application.Tests`, header + explicit types + `this.` per `csharp-aot`): seed like `RoomMarkReadPriorLookupTests` (`InMemoryChatStore`, `InMemoryIdentityStore`, `FakeTimeProvider`, seeded room via `SeedRoom`, members via `CreateProvisionedMemberAsync`). Guard unit tests calling `CallerRoomAccessGuard.RequireRoomActorAsync` directly:
   - `RequireRoomActor_EmptyOrganizationOrMember_ReturnsUnauthorized`
   - `RequireRoomActor_EmptyRoomId_ReturnsInvalid`
   - `RequireRoomActor_InactiveCaller_ReturnsForbidden` (member with `MemberStatus.Disabled`/non-Active; use whichever non-active value `MemberStatus` defines)
   - `RequireRoomActor_UnknownRoom_ReturnsNotFoundWithCallerAndNullRoom`
   - `RequireRoomActor_NonMemberOfPrivateChannel_ReturnsOkWithNullMembership` (this is the behaviour that distinguishes it from `RequireRoomMemberAsync`)
   - `RequireRoomActor_Member_ReturnsOkWithCallerRoomAndMembership`
   - `RequireRoomMember_NonMemberOfPrivateChannel_StillReturnsResolveNonMemberStatus` and `RequireRoomMember_ArchivedRoomWithRequireActiveRoom_StillReturnsForbidden` (locks the refactored `RequireRoomMemberAsync`).
   Service-level parity tests using `RoomModerationService` constructed like `ChatRoomServiceComposer.cs:33` (`new RoomModerationService(chatStore, chatStore, identity, realtime, realtime, time)`; reuse a small recording `IRealtimePublisher` like the one in `RoomMarkReadPriorLookupTests.cs` if needed): `DeleteRoom_NonMemberOrganizationAdmin_Succeeds`, `DeleteRoom_NonMemberRegularMember_ReturnsForbidden`, `DeleteRoom_UnknownRoom_ReturnsNotFound`, `DeleteRoom_InactiveCaller_ReturnsForbidden`, `RemoveRoomMember_TargetNotInRoom_ReturnsNotFound`, `SetRoomMemberRole_DirectRoom_ReturnsInvalid`, `UpdateRoomManagement_NonMemberRegularMember_ReturnsForbidden`. Each asserts the exact `OpStatus`. Use `RequestContext` building as in `RoomMarkReadPriorLookupTests.Context` (`:201-215`), varying `OrganizationRole`.
5. `tests/architecture/Nx.Architecture.Tests/RoomModerationGuardStructureTests.cs` (new, namespace `Nx.Architecture.Tests`, model on `ChatReadPathStructureTests.cs:55-75`; read sources with `File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat", ...))`):
   - `RoomModerationService_DoesNotRunTheGuardSequenceItself`: source of `RoomModerationService.cs` does not contain `RequireActiveCallerAsync(` and does not contain `GetRoomAsync(`; every line containing `GetRoomMemberAsync(` also contains `targetMemberId` (caller membership comes only from the guard).
   - `RoomModerationService_ResolvesTheActorThroughTheSharedGuard`: source contains `CallerRoomAccessGuard` + `RequireRoomActorAsync(` and contains `RequireRoomMemberAsync(` (list-members path).
   - `CallerRoomAccessGuard_LoadsRoomAndMembershipInExactlyOnePlace`: `CallerRoomAccessGuard.cs` has exactly one occurrence of `GetRoomAsync(` and exactly one of `GetRoomMemberAsync(`.
   No line-count assertions.

## Constraints

- Skills: `csharp-aot`, `chat-domain`, `testing`, `do-not-do`, `review-gates`. Explicit types (no `var`), `this.` on instance members, 2-line PPN Systems Apache-2.0 header, `.ConfigureAwait(false)` in `server/`, `.ConfigureAwait(true)` in tests as the existing tests do.
- Plausible wrong fix: calling `RequireRoomMemberAsync` from moderation. That turns a non-member organization Admin/Owner into `Forbidden`/`NotFound` before `RoomAuthorizer` is consulted, silently removing admin moderation of rooms they have not joined. The new `RequireRoomActorAsync` must NOT map a null membership to a status; `DeleteRoom_NonMemberOrganizationAdmin_Succeeds` pins this.
- Second plausible wrong fix: reordering lookups (e.g. loading the target membership before the room, or validating arguments after the guard). Keep the order: argument validation, caller, room, caller membership, (Direct check), target membership, authorize.
- Do not edit existing tests (including `ChatRoomLifecycleStructureTests`, which still carries line pins removed by prompt 215; leave to that prompt). Do not touch other services, `RoomAuthorizer`, the handlers, or `IRoomModerationService`; no contract, wire, or DB change; `WireProtocol.Version` stays 1.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `RoomModerationService.cs` contains no `RequireActiveCallerAsync(` and no `GetRoomAsync(`, and every `GetRoomMemberAsync(` in it names `targetMemberId`; `RoomModerationGuardStructureTests` (3 tests) pass.
- [ ] `CallerRoomAccessGuard.cs` has exactly one `GetRoomAsync(` and one `GetRoomMemberAsync(`; `RequireRoomMemberAsync` keeps its signature and all pre-existing tests for `RoomBoardService`, `RoomMessageActionService`, `RoomReactionService`, `RoomPreferenceService`, `StorageService` pass unmodified.
- [ ] `RoomActorGuardTests` all pass; in particular `RequireRoomActor_NonMemberOfPrivateChannel_ReturnsOkWithNullMembership` (status `OpStatus.Ok`, `Membership` null), `RequireRoomMember_NonMemberOfPrivateChannel_StillReturnsResolveNonMemberStatus` (`ChatDomainPolicy.ResolveNonMemberStatus(RoomKind.PrivateChannel)`), and `DeleteRoom_NonMemberOrganizationAdmin_Succeeds` (`OpStatus.Ok`) / `DeleteRoom_NonMemberRegularMember_ReturnsForbidden` (`OpStatus.Forbidden`).
- [ ] `OrganizationUnitManagedRoomTests`, `MentionSendPathTests`, `StorageAndManagementTests` and every other existing test in `Nx.Application.Tests`, `Nx.Host.Tests` and `Nx.Architecture.Tests` pass without modification (Testcontainers-based tests are verified by CI only).
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName!~Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `IdentitySessionService`, `MemberAdminService`, `OrganizationRbacService` and every other service; do not migrate other callers of `RequireRoomMemberAsync` or add new guard methods for them.
- Changing which roles may moderate, any `RoomAuthorizer` rule, `OpStatus` codes, notifications, or store/SQL code.
- Removing line-count pins in existing architecture tests (prompt 215).
- Splitting `RoomModerationService` into several classes or changing its constructor/DI registration (`ChatServices.cs`, `ChatComposition.cs` stay untouched).
