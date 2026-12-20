# 263 — Cache the chat-receipts setting on the typing hot path

> **Type:** perf
> **Scope:** `server/chat` (`RoomPresenceService.SetTypingAsync`), `server/identity` (`OrganizationSettingsService`), Host composition
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Application/Chat/ChatReceiptsSettingCache.cs` (new)
> - `server/Nx.Application/Chat/RoomPresenceService.cs`
> - `server/Nx.Application/Identity/OrganizationSettingsService.cs`
> - `server/Nx.Host/Composition/ChatComposition.cs`
> - `server/Nx.Host/Composition/IdentityComposition.cs`
> - `server/Nx.Host/Composition/PostgresHost.cs`
> - `tests/server/Nx.Application.Tests/ChatReceiptsSettingCacheTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/TypingHotPathStructureTests.cs` (new)

## Context

`SetTyping` (`0x2080`) fires on keystrokes and is the highest-frequency authenticated write packet. Each call runs four store lookups: caller, room, membership, and the organization record read only for `ChatReceiptsEnabled`. The organization setting changes rarely, only through `OrganizationSettingsService.SetChatReceiptsEnabledAsync`. This prompt reads that setting through a small per-organization cache with explicit invalidation on settings change plus a short TTL backstop, and leaves caller, room and membership checks live on every call (permissions are unchanged). There is no Redis and no new wire contract. Nx hosts one organization entirely on one node (`AGENTS.md`, Topology), so a process-local cache invalidated by the same process's settings write is correct.

## Findings

- Verified: `SetTypingAsync` calls `CallerRoomAccessGuard.RequireRoomMemberAsync` (member lookup, `GetRoomAsync`, `GetRoomMemberAsync`), then `ReceiptsEnabledAsync` — `server/Nx.Application/Chat/RoomPresenceService.cs:56-58,71`.
- Verified: `ReceiptsEnabledAsync` calls `IOrganizationStore.GetOrganizationAsync` on every call and returns `organization is not null && organization.ChatReceiptsEnabled`; a null store yields `false` — `RoomPresenceService.cs:128-137`.
- Verified: the guard's three lookups are `GetActiveCallerAsync`, `GetRoomAsync`, `GetRoomMemberAsync` — `server/Nx.Application/Chat/CallerRoomAccessGuard.cs:70-89`. `GetRoomReadStatesAsync` shares `ReceiptsEnabledAsync` — `RoomPresenceService.cs:98`.
- Verified: the only writer of the setting is `OrganizationSettingsService.SetChatReceiptsEnabledAsync`, which delegates to `IOrganizationStore.SetChatReceiptsEnabledAsync` — `server/Nx.Application/Identity/OrganizationSettingsService.cs:48-59`.
- Verified: both services are composed separately in `PostgresHost` (`chatPresenceFactory` at `server/Nx.Host/Composition/PostgresHost.cs:71-79`, `organizationSettingsFactory` at `:124-126`) via `ChatComposition.CreateChatServices` (`server/Nx.Host/Composition/ChatComposition.cs:43-70`, `new RoomPresenceService(...)` at `:69`) and `IdentityComposition.CreateOrganizationSettingsService` (`server/Nx.Host/Composition/IdentityComposition.cs:39-40`).
- Verified: existing Host integration tests build their own `OrganizationSettingsService` and `ChatComposition.CreateChatServices` over shared in-memory stores without a cache (`tests/server/Nx.Host.Tests/OrganizationSettingsWebSocketIntegrationTests.cs:140-142`). The new cache parameters must therefore be optional and default to the current uncached behaviour, so those tests stay unedited and correct.
- Verified: `OrganizationId` is a `readonly record struct` (usable as a dictionary key) — `server/Nx.Domain/Identifiers/OrganizationId.cs:12`.
- Verified: an NSubstitute pass-through pattern for counting store calls already exists — `tests/server/Nx.Application.Tests/ChatReadPathGuardTests.cs:40-50,76-84`. Existing typing behaviour tests must keep passing — `tests/server/Nx.Application.Tests/RoomPresenceServiceTests.cs:43-97`.
- Verified: `PostgresHost_KeepsStartupSideEffectOrder` pins the token order `PostgresStores.Create`, `BootstrapAsync`, `Startup.BuildHost(` — `tests/architecture/Nx.Architecture.Tests/HostCompositionStructureTests.cs:73-92`. Create the cache after `PostgresStores.Create` and before `Startup.BuildHost(`, without adding or reordering those tokens.
- Suspected: `RoomMessagingService.PublishReadReceiptAsync` (`server/Nx.Application/Chat/RoomMessagingService.cs:350-363`) reads the same setting on mark-read. It is deliberately NOT changed here (see Out of scope).

## Tasks

1. Create `server/Nx.Application/Chat/ChatReceiptsSettingCache.cs`: `public sealed class ChatReceiptsSettingCache` (namespace `Nx.Application.Chat`, standard 2-line header, explicit types, `this.` on instance members).
   - `public static readonly TimeSpan DefaultTimeToLive = TimeSpan.FromSeconds(30);`
   - Constructor `(IOrganizationStore store, TimeProvider time, TimeSpan timeToLive)`; `ArgumentNullException.ThrowIfNull` on both references; `ArgumentOutOfRangeException` when `timeToLive <= TimeSpan.Zero`.
   - `public async ValueTask<bool> IsEnabledAsync(OrganizationId organizationId, CancellationToken ct = default)`. On a fresh cache hit, return it with no store call. Otherwise capture the generation counter, call `store.GetOrganizationAsync(organizationId, ct)`, and return `organization is not null && organization.ChatReceiptsEnabled` (identical result to today). Insert into the `ConcurrentDictionary<OrganizationId, Entry>` (`Entry` = enabled flag + expiry from `time.GetUtcNow() + timeToLive`) only when the organization record is non-null AND the generation is unchanged since the read began. A not-found organization (`null`) is never cached (fail closed, re-read next time).
   - `public void Invalidate(OrganizationId organizationId)`: `Interlocked.Increment` the generation counter (so an in-flight stale read cannot repopulate), then `TryRemove` the organization's entry.
   - The key is always the caller-supplied `OrganizationId` (always `context.OrganizationId`), so one organization's entry can never answer for another.
   - No logging of any kind. No message text exists on this path.
2. Edit `server/Nx.Application/Chat/RoomPresenceService.cs`. Add a trailing optional constructor parameter `ChatReceiptsSettingCache? receiptsCache = null` (keep the existing four parameters and their order so `RoomPresenceServiceTests` and `ChatReadPathGuardTests` still compile). In `ReceiptsEnabledAsync`: when `receiptsCache` is not null return `await receiptsCache.IsEnabledAsync(organizationId, ct)`. Otherwise keep the current body, but only that single `GetOrganizationAsync` call remains in the file's fallback branch. Leave `CallerRoomAccessGuard` use, the archived/`CanFanOutTyping` early returns, and the `_notifier is null` check exactly as they are. The `_notifier is null` check still runs before the setting is read.
3. Edit `server/Nx.Application/Identity/OrganizationSettingsService.cs`. Add a trailing optional constructor parameter `ChatReceiptsSettingCache? receiptsCache = null`. In `SetChatReceiptsEnabledAsync`, after the guard passes, wrap the store call in `try { ... } finally { this._receiptsCache?.Invalidate(context.OrganizationId); }` so the entry is dropped even if the write throws or returns `NotFound`. `GetChatSettingsAsync` still reads the store directly (admin read must be fresh).
4. Edit `server/Nx.Host/Composition/IdentityComposition.cs`: `CreateOrganizationSettingsService(IOrganizationStore store, TimeProvider time, ChatReceiptsSettingCache? receiptsCache = null)` passes it through. Edit `server/Nx.Host/Composition/ChatComposition.cs`: `CreateChatServices(...)` gains a trailing optional `ChatReceiptsSettingCache? receiptsCache = null`, forwarded to `new RoomPresenceService(stores.Rooms, memberDirectory, organizationStore, presenceNotifier, receiptsCache)`. Neither file creates a cache itself.
5. Edit `server/Nx.Host/Composition/PostgresHost.cs`: after `PostgresStores.Create(dataSource)` and before `Startup.BuildHost(` create exactly one `ChatReceiptsSettingCache receiptsCache = new(stores.Identity.Organizations, TimeProvider.System, ChatReceiptsSettingCache.DefaultTimeToLive);` and pass the same instance to the `CreateChatServices` call in `chatPresenceFactory` and the `CreateOrganizationSettingsService` call in `organizationSettingsFactory`.
6. Create `tests/server/Nx.Application.Tests/ChatReceiptsSettingCacheTests.cs` (behaviour; builds the service like `RoomPresenceServiceTests`/`ChatReadPathGuardTests`: `InMemoryIdentityStore`, `InMemoryChatStore`, `FakeTimeProvider`, NSubstitute pass-throughs that count calls to `IRoomStore.GetRoomAsync`, `IRoomStore.GetRoomMemberAsync`, `IMemberDirectoryReader.GetMemberAsync`, `IOrganizationStore.GetOrganizationAsync`):
   - `SetTyping_FirstCall_PerformsExactlyFourStoreLookups`: one member, one room (small, public); after the first `SetTypingAsync`, each of the four calls was received exactly once and the organization lookup used the context's `OrganizationId`.
   - `SetTyping_SteadyState_PerformsExactlyThreeStoreLookupsPerKeystroke`: after a warm-up call, 10 further `SetTypingAsync` calls add exactly 10 `GetMemberAsync`, 10 `GetRoomAsync`, 10 `GetRoomMemberAsync` and 0 `GetOrganizationAsync`; the recording notifier saw 11 typings.
   - `SetTyping_ReceiptsDisabledThroughSettingsService_IsObservedImmediately`: the cache is shared with a real `OrganizationSettingsService(identity, time, cache)`. Warm the cache with typing (publishes). Call `SetChatReceiptsEnabledAsync(ctx with Permissions.OrganizationSettingsManage, false)` (reuse `OrganizationUnitHarness.ContextWithPermissions`). With NO clock advance, the next typing publishes nothing (`OpStatus.Ok`). Re-enable and the next typing publishes again.
   - `Invalidate_WhenSettingsWriteThrows_StillDropsTheEntry`: the store substitute throws from `SetChatReceiptsEnabledAsync`; after the exception the next `IsEnabledAsync` re-reads the store.
   - `IsEnabled_AfterTimeToLive_ReadsStoreAgain`: advance `FakeTimeProvider` by `timeToLive + 1 s` and assert `GetOrganizationAsync` is received twice in total; just before expiry it is received once.
   - `IsEnabled_InvalidateDuringInFlightRead_DoesNotCacheTheStaleValue`: the substitute's `GetOrganizationAsync` callback calls `cache.Invalidate(org)` before returning; the next `IsEnabledAsync` calls the store again (received twice).
   - `IsEnabled_UnknownOrganization_ReturnsFalseAndIsNotCached`: two calls, `GetOrganizationAsync` received twice, both `false`.
   - `IsEnabled_TwoOrganizations_AreCachedIndependently`: organization A enabled, B disabled; results differ and each `GetOrganizationAsync` call carried the matching `OrganizationId`; `Invalidate(A)` leaves B's entry served from cache.
   - `Constructor_NonPositiveTimeToLive_Throws` (`TimeSpan.Zero` and negative).
7. Create `tests/architecture/Nx.Architecture.Tests/TypingHotPathStructureTests.cs` (structural, no line counts; use `RepositoryLayout.Root` source reads as in `ChatReadPathGuardStructureTests`):
   - `RoomPresenceService_ReadsReceiptsSettingOnlyThroughTheCacheOrOneFallbackCall`: `RoomPresenceService.cs` contains `GetOrganizationAsync(` exactly once and contains `ChatReceiptsSettingCache`.
   - `OrganizationSettingsService_InvalidatesTheCacheInAFinallyBlock`: source contains `Invalidate(` and `finally`.
   - `ReceiptsCache_IsCreatedOnlyInPostgresHost`: `PostgresHost.cs` contains `new ChatReceiptsSettingCache(` exactly once, and no other file under `server/` (scan `*.cs`, skip `bin`/`obj`) contains `new ChatReceiptsSettingCache(` (a private per-consumer cache would go stale).
   - `ChatReceiptsSettingCache_IsSealedWithTheNarrowSurface`: via reflection on `typeof(Nx.Application.Chat.ChatReceiptsSettingCache)` it is sealed and its public instance methods declared on the type are exactly `Invalidate` and `IsEnabledAsync`.

## Constraints

- Permissions and behaviour must not change: caller activity, room existence, membership, archived/size gates, `OpStatus` mapping and notifier arguments stay identical; only the organization-setting read is cached (`chat-domain`, `identity-and-deployment`).
- Every store read stays scoped by `organization_id`; the cache key is `OrganizationId` taken only from `RequestContext` (`identity-and-deployment`, `do-not-do`). No cross-organization sharing; no new SQL and no migration (latest is 0021; do not add one).
- No new packets, opcodes, or wire contract; `WireProtocol.Version` stays 1; no golden manifest change (`do-not-do`).
- Do NOT cache the caller, room or membership lookups: they carry authorization, so a cache would keep serving access to a removed or deactivated member. That is the plausible wrong fix.
- Do NOT use `IMemoryCache`, Redis or a static singleton. Use a plain `ConcurrentDictionary` held by an instance created in `PostgresHost` (`csharp-aot`; no Redis backplane in v1).
- No logging in the new code, and never log message text (`do-not-do`).
- Executors have no Docker: only tests that run without Testcontainers are in scope. Do not weaken, skip or delete existing tests. Do not add any line-count test.
- C# 14 / Native AOT discipline: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, no `Nx` type prefixes, no `System.Security.Cryptography` in `server/` (`csharp-aot`).
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Steady-state `RoomPresenceService.SetTypingAsync` performs exactly 3 store lookups per call (`GetMemberAsync`, `GetRoomAsync`, `GetRoomMemberAsync`) and 0 `GetOrganizationAsync`; the first call performs exactly 4 — `ChatReceiptsSettingCacheTests.SetTyping_FirstCall_PerformsExactlyFourStoreLookups` and `SetTyping_SteadyState_PerformsExactlyThreeStoreLookupsPerKeystroke` pass.
- [ ] After `OrganizationSettingsService.SetChatReceiptsEnabledAsync(..., false)` returns `OpStatus.Ok`, the very next `SetTypingAsync` returns `OpStatus.Ok` with no typing published and no clock advance; re-enabling publishes again — `SetTyping_ReceiptsDisabledThroughSettingsService_IsObservedImmediately` passes.
- [ ] TTL expiry, in-flight-invalidation, throwing-write, unknown-organization, two-organization and constructor tests in `ChatReceiptsSettingCacheTests` pass.
- [ ] Existing `RoomPresenceServiceTests`, `ChatReadPathGuardTests` and `OrganizationSettingsServiceTests` pass unedited; `OrganizationSettingsWebSocketIntegrationTests` source is unedited.
- [ ] `TypingHotPathStructureTests` passes (4 facts) and fails if `RoomPresenceService` regains a second `GetOrganizationAsync(` call, if the `finally` invalidation is removed, or if a second `new ChatReceiptsSettingCache(` appears.
- [ ] `HostCompositionStructureTests.PostgresHost_KeepsStartupSideEffectOrder` still passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~ChatReceiptsSettingCacheTests|FullyQualifiedName~RoomPresenceServiceTests|FullyQualifiedName~ChatReadPathGuardTests|FullyQualifiedName~OrganizationSettingsServiceTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet build tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release
```

## Out of scope

- `RoomMessagingService.PublishReadReceiptAsync` (mark-read) reading the same setting; adopting the cache there is a separate follow-up.
- Coalescing caller/room/membership into one query or changing `IRoomStore`/`IMemberDirectoryReader` (needs new store methods and Postgres SQL, and would touch in-flight store paths).
- Client-side typing throttling, the `[PacketRateLimit(10, 5)]` on `SetTyping`, packet shapes, and any contract or manifest change.
- Caching any other organization field, or changing `IdentitySessionService`/session resume reads.
- Any database migration or schema change.
