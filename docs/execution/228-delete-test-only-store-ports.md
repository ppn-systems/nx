# 228 — Delete the test-only store methods `IPushDeliveryStore.ListActiveDevicesAsync` and `IRoutingSettingsStore.GetCycleAsync` and shrink the StoreInterfaceCallerGuard allow-list

> **Coordinator decisions (binding):**
> - Nx is in the dev phase: no wire contract, golden manifest or migration change; `WireProtocol.Version` stays 1. No SQL statement that production runs is edited.
> - Owner wants dead code deleted and locked by tests. The three allow-listed methods of prompt 219 have no production caller. This prompt deletes TWO of them. The third, `INotificationOutboxStore.ListNotificationOutboxAsync`, needs edits to `server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs` and `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs`, which another open PR owns; it stays allow-listed here and gets its own follow-up prompt once that PR merges.
> - The executor has no Docker. The Testcontainers tests edited here (`PostgresPushDeliveryStoreIntegrationTests`, `DeferredSessionAdoptionIntegrationTests`, `RoutingStoreIntegrationTests`) are run by CI only: say so in the PR body and list which tests did not run locally. Never skip or weaken a test.
> - Never add a per-file line-count test (owner decision). Locking is structural (reflection and source scans).
> - Never write "Org" for Organization. No `Nx` prefix on new C# type names.

> **Type:** refactor
> **Scope:** `server/push`, `server/omnichannel routing` persistence ports, the in-memory and satellite test doubles, and the tests that read the deleted members
> **Depends on:** 219 (merged)
> **Declared paths:**
> - `server/Nx.Abstractions/Persistence/Push/IPushDeliveryStore.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IRoutingSettingsStore.cs`
> - `server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs`
> - `server/Nx.Infrastructure/Persistence/Push/PushSql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresRoutingSettingsStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryRoutingStore.cs`
> - `tests/satellites/Nx.FCM.Tests/TestSupport.cs`
> - `tests/server/Nx.Application.Tests/TenantScopedReader.cs` (new)
> - `tests/server/Nx.Application.Tests/PostgresPushDeliveryStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/DeferredSessionAdoptionIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/RoutingStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/RoutingServiceTests.cs`
> - `tests/server/Nx.Application.Tests/RoutingSweepCharacterizationTests.cs`
> - `tests/server/Nx.Application.Tests/RoutingSweepSnapshotTests.cs`
> - `tests/server/Nx.Application.Tests/StorageAndManagementTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/StoreInterfaceCallerGuardTests.cs`

## Context

Prompt 219 added `StoreInterfaceCallerGuardTests.StoreInterfaceMethods_EachHaveAProductionCaller`, which flags any `server/Nx.Abstractions/Persistence/` interface method that no production file (`contracts server satellites client ui app wasm`) calls. Three methods were kept on an allow-list as "test observation seams". The owner now wants that dead code removed instead of excused. Two of the three can be removed without touching any file that another open PR owns. Tests that used them must prove the same facts through another path: the existing tenant-pinned runtime connection (`OrganizationDbSession.OpenAsync`, the same session type the stores use) for Postgres tests, and a non-interface inspector on the in-memory double for service tests.

## Findings

- Verified: `IPushDeliveryStore.ListActiveDevicesAsync` is declared at `server/Nx.Abstractions/Persistence/Push/IPushDeliveryStore.cs:29-30` and implemented at `server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs:137-158`; its only SQL is `PushSql.ListActiveDevices` (`PushSql.cs:53-58`). Production loads devices inside `ClaimPushJobsAsync` with a different statement, `PushSql.ListActiveDevicesForMembers` (`PostgresPushDeliveryStore.cs:101`, `PushSql.cs:46-51`); that statement and `ReadDeviceAsync` (`:253`, also used at `:110` and `:226`) stay.
- Verified: `IRoutingSettingsStore.GetCycleAsync` is declared at `server/Nx.Abstractions/Persistence/Omnichannel/IRoutingSettingsStore.cs:46-47` and implemented at `PostgresRoutingSettingsStore.cs:189-198`. It calls `RoutingSessionQueries.ReadCycleAsync` (`RoutingSessionQueries.cs:43`) and `RoutingSql.GetCycle` (`RoutingSql.cs:92`), which production also uses in `PostgresAutoAssignStore.cs:202`. Therefore `ReadCycleAsync`, `RoutingSql.GetCycle` and `CycleSlot` all stay; only the port method and its Postgres/in-memory implementations go.
- Verified: `SqlSmokeCatalog` (`tests/server/Nx.Application.Tests/SqlSmokeCatalog.cs:19-23`) discovers SQL constants by reflection, so removing `PushSql.ListActiveDevices` needs no catalog edit (that file is owned by another open PR; do not touch it). `SqlTenantIsolationGuardTests.cs:137` lists `RoutingSql.GetCycle`, which stays.
- Verified: every caller of `ListActiveDevicesAsync`: `PostgresPushDeliveryStoreIntegrationTests.cs:131,137,235,237,238,255,258,275,279,280`; `DeferredSessionAdoptionIntegrationTests.cs:227` (round-trip test `ListActiveDevices_DeferredStore_SavesOneRoundTripVersusOpenAsync`, `:213-231`) and `:293` (`ListActiveDevices_OtherOrganization_ReturnsEmpty`); the FCM double `tests/satellites/Nx.FCM.Tests/TestSupport.cs:164-165` (returns an empty list, no caller).
- Verified: every caller of `GetCycleAsync`: `RoutingServiceTests.cs:197`, `RoutingSweepCharacterizationTests.cs:132,239,290,491` (the `_routing` field is an `InMemoryRoutingStore`, `:52,60`), `RoutingStoreIntegrationTests.cs:176` (Postgres, after `ResetCycleAsync`), pass-through wrappers in `RoutingSweepSnapshotTests.cs:419-420` and `StorageAndManagementTests.cs:568-569`, and the double `InMemoryRoutingStore.cs:145-152`.
- Verified: `InMemoryRoutingStore` already has a non-interface inspector, `VisibilityOf` (`:45`), so a cycle inspector follows an existing pattern.
- Verified: tests already open tenant-pinned runtime sessions directly, e.g. `PrivacyNoticeStoreIntegrationTests.cs:133` and `ChannelAccountAuditStoreIntegrationTests.cs:185` (`OrganizationDbSession.OpenAsync(_runtimeDataSource!, organization)`, then `new NpgsqlCommand(sql, db.Connection, db.Transaction)`). `Nx.Infrastructure` exposes internals to `Nx.Application.Tests` (`Nx.Infrastructure.csproj:4`).
- Verified: the guard's allow-list is `StoreInterfaceCallerGuardTests.cs:21-27`; the scanner's stale-entry check (`StaleAllowList`) already fails when an allow-listed method has a caller or no longer exists.
- Suspected: none. Why the third method is excluded (verified): its removal needs `ChatSql.cs` (`ListNotificationOutbox`, `ChatSql.cs:307`) and `InMemoryChatStore.cs` (`:721`), both owned by an open PR.

## Tasks

1. **Delete `ListActiveDevicesAsync`.** Remove the member and its summary from `IPushDeliveryStore.cs`, the `public async Task<IReadOnlyList<PushDeviceRecord>> ListActiveDevicesAsync(...)` method (with its `/// <inheritdoc />`) from `PostgresPushDeliveryStore.cs`, the `ListActiveDevices` constant from `PushSql.cs` (keep `ListActiveDevicesForMembers` and `DeviceColumns`), and the `ListActiveDevicesAsync` member of the FCM double in `tests/satellites/Nx.FCM.Tests/TestSupport.cs`. Remove any `using` that becomes unused (warnings are errors).
2. **Delete `GetCycleAsync`.** Remove the member from `IRoutingSettingsStore.cs`, the method from `PostgresRoutingSettingsStore.cs`, the method from `InMemoryRoutingStore.cs`, and the two pass-through wrappers in `RoutingSweepSnapshotTests.cs` and `StorageAndManagementTests.cs`. Update the interface summary so it no longer claims "diagnostics and tests" for the cycle (the cycle is still reset through `ResetCycleAsync`).
3. **Add a test-only Postgres reader.** Create `tests/server/Nx.Application.Tests/TenantScopedReader.cs`: `internal static class TenantScopedReader` with `internal static async Task<IReadOnlyList<T>> QueryAsync<T>(NpgsqlDataSource runtime, OrganizationId organization, string sql, Func<NpgsqlDataReader, T> map, params object[] args)`. It opens `OrganizationDbSession.OpenAsync(runtime, organization)`, runs `sql` on `session.Connection`/`session.Transaction` with positional parameters, maps rows, disposes the session without commit. It is deliberately the runtime role (not the admin connection) so Row Level Security still decides what is visible; callers pass SQL WITHOUT an `organization_id` predicate when the test is about isolation. 2-line PPN Systems Apache-2.0 header, explicit types, no `var`.
4. **Rewrite the push call sites** in `PostgresPushDeliveryStoreIntegrationTests.cs`: add `private Task<IReadOnlyList<(Guid Id, string Token)>> ActiveDevicesAsync(OrganizationId organization, MemberId member)` calling `TenantScopedReader.QueryAsync(_runtimeDataSource!, organization, "SELECT id, token FROM push_device WHERE member_id = $1 AND invalidated_at IS NULL ORDER BY created_at, id;", ..., member.Value)`, and replace each `_store.ListActiveDevicesAsync(o, m)` with it, keeping every assertion value identical (`Assert.Empty`, `Assert.Single`, `Assert.Equal(otherSession.Id, ...)`, `Assert.Equal(["t2","t3","t4"], tokens ordered)`, `.Id` comparisons adapt to the tuple). The cross-organization assertion `Assert.Empty(await ActiveDevicesAsync(organizationB, memberA))` in `OtherOrganization_CannotSeeDevicesOrJobs` now proves Row Level Security alone (no `organization_id` predicate), which is at least as strong as before. The existing `ClaimPushJobsAsync` assertions in that test (`Devices` of the claimed job) keep covering the production device read.
5. **Rewrite the Deferred tests** in `DeferredSessionAdoptionIntegrationTests.cs`: delete `ListActiveDevices_DeferredStore_SavesOneRoundTripVersusOpenAsync` (the code it measured no longer exists; `ClaimPushJobsAsync` intentionally stays on `OpenAsync`, and the other deferred-store tests stay untouched); replace `ListActiveDevices_OtherOrganization_ReturnsEmpty` with `PushDevice_RuntimeRoleUnderOtherOrganization_SeesNoRows`: `TenantScopedReader.QueryAsync(_harness.Runtime, _organizationB, "SELECT id FROM push_device WHERE member_id = $1;", ..., _memberA.Value)` is empty, AND `AdminScalarAsync<long>("SELECT count(*) FROM push_device WHERE member_id = $1 AND invalidated_at IS NULL;", _memberA.Value)` is `1` (so emptiness cannot be an empty-seed artefact). Keep `using Nx.Infrastructure.Persistence.Push` only if still used (`PushSql.InvalidateDevice` is).
6. **Routing in-memory inspector.** In `InMemoryRoutingStore.cs` add, next to `VisibilityOf`, `public IReadOnlyList<CycleSlot> CycleOf(OrganizationId organizationId, Guid channelAccountId)` returning a copy of `_cycles[(organizationId, channelAccountId)]` under `_gate` (empty list when absent), with a one-line summary saying it is a double-only inspector, not a port member. Replace `await _routing.GetCycleAsync(o, a).ConfigureAwait(...)` by `_routing.CycleOf(o, a)` in `RoutingServiceTests.cs:197` and `RoutingSweepCharacterizationTests.cs:132,239,290,491` (the `CycleAsync` helper at `:489-493` becomes synchronous or stays `async`-free; keep its returned tuple list shape so every literal-array assertion is unchanged). Do not change any other assertion in those files.
7. **Routing Postgres call site.** `RoutingStoreIntegrationTests.cs:176`: replace with `Assert.Empty(await TenantScopedReader.QueryAsync(_runtimeDataSource!, organization, "SELECT member_id FROM omni_routing_cycle WHERE channel_account_id = $1;", static r => r.GetGuid(0), account))`, and remove the now unused `restartedSettings` only if nothing else uses it (it still calls `ResetCycleAsync`, so it stays).
8. **Shrink the guard.** In `StoreInterfaceCallerGuardTests.cs` keep the scanner, the self-test and the stale-entry check unchanged; reduce `s_allowList` to exactly one entry, `["INotificationOutboxStore.ListNotificationOutboxAsync"]` (keep its reason, add "deleted by the follow-up prompt once ChatSql.cs and InMemoryChatStore.cs are free"). Add `[Fact] DeletedTestOnlyPorts_StayDeleted`:
   - `Assert.Null(typeof(Nx.Abstractions.Persistence.Push.IPushDeliveryStore).GetMethod("ListActiveDevicesAsync"))` and `Assert.Null(typeof(Nx.Abstractions.Persistence.Omnichannel.IRoutingSettingsStore).GetMethod("GetCycleAsync"))`.
   - A source scan over every `*.cs` under `server`, `satellites`, `tests` (reuse `EnumerateCs`, skip this test file by name) failing with the hit list if any file contains `ListActiveDevicesAsync`, `GetCycleAsync`, or the regex `\bPushSql\.ListActiveDevices\b` / `\bconst string ListActiveDevices\b`. This catches a resurrected double, wrapper or SQL constant, which the production-only scanner cannot see.
   - `RoutingSessionQueries.ReadCycleAsync` must still exist: assert the text of `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresAutoAssignStore.cs` contains `RoutingSessionQueries.ReadCycleAsync` (so nobody "cleans up" the live read path).

## Constraints

- Skills: `do-not-do`, `review-gates`, `testing`, `csharp-aot`. Hand-written SQL only, no Dapper/ORM. Explicit types, no `var`, `this.` on instance members, 2-line license header on new files.
- Plausible wrong fix 1: deleting `RoutingSessionQueries.ReadCycleAsync` or `RoutingSql.GetCycle` because "GetCycle is dead". They are the live read inside `PickAsync` (`PostgresAutoAssignStore.cs:202`). Only the port method goes.
- Plausible wrong fix 2: rewriting the Postgres assertions through the admin connection (`ExecAdminAsync`/`AdminScalarAsync`) only. That bypasses Row Level Security and silently weakens the cross-organization tests. Use `TenantScopedReader` (runtime role) for what a tenant can see; the admin scalar is only a seed sanity check.
- Plausible wrong fix 3: leaving the methods on the in-memory double or FCM double "to keep tests compiling". The double must not implement a deleted port member; use `CycleOf`.
- Plausible wrong fix 4: also deleting `ListNotificationOutboxAsync`, or editing `ChatSql.cs`, `InMemoryChatStore*.cs`, `SqlSmokeCatalog.cs`. Those are owned by another open PR; touching them is a blocker, not an ad-hoc change.
- Plausible wrong fix 5: deleting the weaker-looking tests instead of rewriting them. Only the Deferred round-trip test for the deleted method may be deleted (its subject no longer exists).
- No wire contract, golden manifest, migration, `.csproj` change. Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] `git grep -nE "ListActiveDevicesAsync|GetCycleAsync" -- server satellites tests ':!tests/architecture/Nx.Architecture.Tests/StoreInterfaceCallerGuardTests.cs'` prints nothing; `git grep -nE "const string ListActiveDevices\b" -- server` prints nothing while `PushSql.ListActiveDevicesForMembers`, `RoutingSql.GetCycle` and `RoutingSessionQueries.ReadCycleAsync` still exist.
- [ ] `StoreInterfaceCallerGuardTests.s_allowList` holds exactly one key, `INotificationOutboxStore.ListNotificationOutboxAsync`; `StoreInterfaceMethods_EachHaveAProductionCaller`, the scanner self-test, `PushDevice_HasNoLastSuccessTracking`, `InboundEventRecord_HasNoReceivedAtMember` and the new `DeletedTestOnlyPorts_StayDeleted` pass (5 tests). Re-adding `ListActiveDevicesAsync` to `IPushDeliveryStore` makes `StoreInterfaceMethods_EachHaveAProductionCaller` and `DeletedTestOnlyPorts_StayDeleted` fail (confirm once by temporarily adding it, then revert).
- [ ] `RoutingServiceTests` (reset-cycle test) and `RoutingSweepCharacterizationTests` pass with unchanged expected values (empty cycles after `DrainQueueAsync` in the load-balanced and manual cases; the `CycleAsync` tuples), now read through `InMemoryRoutingStore.CycleOf`.
- [ ] CI-only (Docker): `PostgresPushDeliveryStoreIntegrationTests` (all existing tests, same expected values: `Assert.Empty` for organization B and after `InvalidateOwnedDeviceAsync`, `["t2","t3","t4"]` after trim), `DeferredSessionAdoptionIntegrationTests.PushDevice_RuntimeRoleUnderOtherOrganization_SeesNoRows`, `RoutingStoreIntegrationTests` (empty `omni_routing_cycle` after `ResetCycleAsync`). Listed by name in the PR body as not run locally.
- [ ] `git diff --stat` touches only `Declared paths`; no `contracts/`, `.csproj`, migration, `SqlSmokeCatalog.cs`, `ChatSql.cs` or `InMemoryChatStore*.cs`.
- [ ] All Verification commands that can run without Docker exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet build tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~RoutingServiceTests|FullyQualifiedName~RoutingSweepCharacterizationTests|FullyQualifiedName~RoutingSweepSnapshotTests|FullyQualifiedName~StorageAndManagementTests"
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
```

The Testcontainers classes cannot start without Docker; the last command proves they compile. CI runs them.

## Out of scope

- `INotificationOutboxStore.ListNotificationOutboxAsync`, `PostgresNotificationOutboxStore`, `ChatSql.ListNotificationOutbox` and the outbox test call sites (`ChatRoomServiceTests`, `MentionSendPathTests`, `PostgresChatStoreIntegrationTests`): follow-up prompt after the open PR that owns `ChatSql.cs` and `InMemoryChatStore.cs` merges.
- `ListActiveDevicesForMembers`, `ReadDeviceAsync`, `ClaimPushJobsAsync`, `RoutingSql.GetCycle`, `ReadCycleAsync`, `CycleSlot`.
- Any new production read method, any wire contract, migration, golden manifest, `.csproj`, `SqlSmokeCatalog.cs`, `ui/`, `client/`, `app/`, `wasm/`.
