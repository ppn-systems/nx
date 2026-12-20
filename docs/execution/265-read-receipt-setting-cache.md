# 265 — Read the chat-receipts setting through the shared cache on the read-receipt path

> **Type:** perf
> **Scope:** `server/chat` (application service + composition), architecture and behaviour tests
> **Depends on:** 263 (merged; introduced `ChatReceiptsSettingCache`)
> **Declared paths:**
> - `server/Nx.Application/Chat/RoomMessagingService.cs`
> - `server/Nx.Host/Composition/ChatComposition.cs`
> - `tests/server/Nx.Application.Tests/ChatReceiptsSettingCacheTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/TypingHotPathStructureTests.cs`

## Context

Prompt 263 added a process-local per-organization `ChatReceiptsSettingCache` and used it in `RoomPresenceService` for typing. `RoomMessagingService.PublishReadReceiptAsync` (called on every `MarkRoomRead` that advances the cursor in a small room) still loads the whole organization row from the database on every call just to read `ChatReceiptsEnabled`. This prompt routes that call through the same cache, keeping the same fallback shape as `RoomPresenceService`. Invalidation in `OrganizationSettingsService` is untouched.

## Findings

- Verified: `PublishReadReceiptAsync` calls `_organizations.GetOrganizationAsync(...)` on every receipt — `server/Nx.Application/Chat/RoomMessagingService.cs:353-357`.
- Verified: `RoomMessagingService` takes `IOrganizationStore? organizations = null, IRoomPresenceNotifier? presence = null` as its last parameters; it has no cache parameter — `RoomMessagingService.cs:45-55`. `CanPublishReadReceipt` gates on `_presence` and `_organizations` being non-null — `RoomMessagingService.cs:347-348`.
- Verified: the model to copy is `RoomPresenceService`: a nullable `ChatReceiptsSettingCache? receiptsCache = null` last parameter, and `ReceiptsEnabledAsync` that uses the cache when present, else a single fallback `GetOrganizationAsync` call — `server/Nx.Application/Chat/RoomPresenceService.cs:31-45,136-145`.
- Verified: composition builds messaging without the cache: `new(stores.Rooms, stores.Timeline, memberDirectory, realtime, time, logger, storageStore, stores.SendPrecheck, organizationStore, presenceNotifier)` and already receives `receiptsCache` as a parameter — `server/Nx.Host/Composition/ChatComposition.cs:52,69`. The cache is created only in `PostgresHost.cs:68` and must stay so.
- Verified: invalidation lives in `OrganizationSettingsService` (`_receiptsCache`, `Invalidate(` in a `finally`) — `server/Nx.Application/Identity/OrganizationSettingsService.cs:24-27,51-62`; its `GetChatSettingsAsync` read (`:46`) is a user-initiated settings screen read, not a hot path, and stays uncached.
- Verified: the only `GetOrganizationAsync` call sites in `server/Nx.Application` are the cache itself, `OrganizationSettingsService:46`, `RoomPresenceService:143` (fallback) and `RoomMessagingService:355` (grep over `server/Nx.Application`). So no other chat hot path reads the setting; do not look for more.
- Verified: existing constructions of `RoomMessagingService` in tests use positional args without a cache (`tests/server/Nx.Application.Tests/RoomMarkReadPriorLookupTests.cs:43-53`, `ChatSendPathIntegrationTests.cs:293-301`), so an optional trailing parameter keeps them compiling.
- Verified: structural test `RoomPresenceService_ReadsReceiptsSettingOnlyThroughTheCacheOrOneFallbackCall` counts `GetOrganizationAsync(` and requires `ChatReceiptsSettingCache` in source — `tests/architecture/Nx.Architecture.Tests/TypingHotPathStructureTests.cs:19-24`. Behaviour tests live in `tests/server/Nx.Application.Tests/ChatReceiptsSettingCacheTests.cs` (uses `FakeTimeProvider`, `InMemoryIdentityStore`, NSubstitute `IOrganizationStore`, shared `_cache`).
- Prompt 264 (in flight) does not declare `RoomMessagingService.cs` or `ChatComposition.cs`; if master changes them meanwhile, `git merge origin/master` (never rebase) and keep this design.

## Tasks

1. In `server/Nx.Application/Chat/RoomMessagingService.cs` add a field `private readonly ChatReceiptsSettingCache? _receiptsCache;` and a trailing optional constructor parameter `ChatReceiptsSettingCache? receiptsCache = null` (after `presence`); assign it.
2. Add a private `ReceiptsEnabledAsync(OrganizationId organizationId, CancellationToken ct)` mirroring `RoomPresenceService.ReceiptsEnabledAsync`: cache first; else, if `_organizations` is null return `false`; else exactly one fallback `GetOrganizationAsync` call returning `organization is { ChatReceiptsEnabled: true }`. Rewrite `PublishReadReceiptAsync` to use it (keep `CanPublishReadReceipt` as is). Keep the explicit-type, `this.`-free-consistent style of the file.
3. In `server/Nx.Host/Composition/ChatComposition.cs:69` pass `receiptsCache` as the final argument to `new RoomMessagingService(...)`. No other composition change; `PostgresHost.cs` is not edited.
4. Behaviour tests in `ChatReceiptsSettingCacheTests.cs` (new methods, reuse its helpers; build a `RoomMessagingService` with `_cache`, `_identity`, a recording `IRoomPresenceNotifier` and a small room seeded like `RoomMarkReadPriorLookupTests`):
   - `MarkRoomRead_RepeatedAdvances_ReadsSettingOnceWithinTtl`: N=5 cursor advances in a small room; `_organizations` received exactly 1 `GetOrganizationAsync` call; 5 receipts published.
   - `MarkRoomRead_AfterInvalidate_RereadsSetting`: after the first advance call `_cache.Invalidate(org)`, advance again; total store calls = 2.
   - `MarkRoomRead_AfterTtlExpiry_RereadsSetting`: advance `_time` past `s_ttl`; total store calls = 2.
   - `MarkRoomRead_SettingDisabledViaService_PublishesNoReceiptAfterInvalidation`: disable through `OrganizationSettingsService` constructed with `_cache` (it invalidates), advance the cursor, assert no receipt is published.
   - `MarkRoomRead_WithoutCache_UsesSingleFallbackReadPerReceipt`: construct without the cache; one advance performs exactly one `GetOrganizationAsync` call (pins the fallback).
5. Structural tests in `TypingHotPathStructureTests.cs`:
   - `RoomMessagingService_ReadsReceiptsSettingOnlyThroughTheCacheOrOneFallbackCall`: `Count(source, "GetOrganizationAsync(") == 1` and source contains `ChatReceiptsSettingCache`.
   - `ChatReceiptsSetting_IsReadDirectlyOnlyByTheCacheTheSettingsServiceAndTheTwoFallbacks`: enumerate `server/Nx.Application/**/*.cs` (skip `bin`/`obj`, as the existing test does); the only files allowed to contain `GetOrganizationAsync(` are `Chat/ChatReceiptsSettingCache.cs`, `Chat/RoomPresenceService.cs`, `Chat/RoomMessagingService.cs`, `Identity/OrganizationSettingsService.cs`; any other file containing it fails the build.
   - `ChatComposition_PassesTheReceiptsCacheToMessaging`: `ChatComposition.cs` source contains `presenceNotifier, receiptsCache)` on the `RoomMessagingService` construction line (assert the line starting `RoomMessagingService messaging = new(` contains `receiptsCache`).
   Keep the existing tests unchanged; the existing `ReceiptsCache_IsCreatedOnlyInPostgresHost` must still pass.

## Constraints

- Skills: `do-not-do`, `csharp-aot`, `testing`, `review-gates`, `chat-domain`. Follow `prefer-Nalix-standard`: no new caching type; reuse `ChatReceiptsSettingCache` as-is and do not change its public surface (an existing test pins `Invalidate` + `IsEnabledAsync` only).
- Plausible wrong fix: constructing a second cache inside `RoomMessagingService`/`ChatComposition` (breaks single-instance invalidation and the `ReceiptsCache_IsCreatedOnlyInPostgresHost` test), or replacing `IOrganizationStore? organizations` by the cache and dropping the fallback (breaks tests/hosts that compose without the cache and silently disables receipts).
- Do not touch `OrganizationSettingsService` invalidation, wire contracts, migrations, or `WireProtocol.Version`. No line-count assertions.
- File headers (2-line PPN Systems Apache-2.0), explicit types (no `var`), no `Nx`-prefixed type names, never abbreviate Organization.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `PublishReadReceiptAsync` obtains the setting via `ChatReceiptsSettingCache.IsEnabledAsync` when a cache was supplied; with no cache it makes exactly one `GetOrganizationAsync` call.
- [ ] `ChatComposition.CreateChatServices` passes `receiptsCache` to `RoomMessagingService`.
- [ ] `ChatReceiptsSettingCacheTests.MarkRoomRead_RepeatedAdvances_ReadsSettingOnceWithinTtl` asserts 1 store call across 5 receipts; `..._AfterInvalidate_RereadsSetting` and `..._AfterTtlExpiry_RereadsSetting` assert 2 calls; the disable-then-advance test asserts zero receipts published.
- [ ] `TypingHotPathStructureTests` new tests fail if a file other than the four allowed ones in `server/Nx.Application` calls `GetOrganizationAsync(`, or if `RoomMessagingService.cs` has more than one such call or loses the cache reference.
- [ ] Existing `RoomMarkReadPriorLookupTests`, `ChatReceiptsSettingCacheTests`, `OrganizationSettingsServiceTests` and `TypingHotPathStructureTests` pass unchanged.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never in parallel:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Caching `OrganizationSettingsService.GetChatSettingsAsync` (settings screen, not hot).
- Changing the cache TTL, its API, or where it is created (`PostgresHost.cs`).
- Message-send path, typing path changes, any packet, contract, migration or client change.
