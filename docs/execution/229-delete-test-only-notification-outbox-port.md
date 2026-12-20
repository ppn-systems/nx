# 229 — Delete the test-only `INotificationOutboxStore` port and empty the StoreInterfaceCallerGuard allow-list

> **Coordinator decisions (binding):**
> - Nx is in the dev phase: no wire contract, golden manifest or migration change; `WireProtocol.Version` stays 1. No SQL statement that production runs is edited.
> - Owner wants dead code deleted and locked by tests. This prompt finishes the cleanup started by prompt 219 (allow-list) and prompt 228 (first two ports). `INotificationOutboxStore.ListNotificationOutboxAsync` is the last allow-listed method. Prompt 228 left it because `ChatSql.cs` and `InMemoryChatStore.cs` were owned by prompt 222 (`room-block-sharing`, merged as #310). Those files are free now.
> - The executor has no Docker. The Testcontainers test edited here (`PostgresChatStoreIntegrationTests`) runs in CI only: say so in the PR body and name the test that did not run locally. Never skip or weaken a test.
> - Never add a per-file line-count test (owner decision). Locking is structural (reflection, file existence, source scans).
> - Never write "Org" for Organization. No `Nx` prefix on new C# type names.

> **Type:** refactor
> **Scope:** `server/chat persistence` (outbox read port), the in-memory chat double, the tests that read the deleted port, and the architecture guard
> **Depends on:** 219 (merged), 228 (merged), 222 (merged)
> **Declared paths:**
> - `server/Nx.Abstractions/Persistence/INotificationOutboxStore.cs` (delete)
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresNotificationOutboxStore.cs` (delete)
> - `server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs`
> - `tests/server/Nx.Application.Tests/PostgresChatStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/ChatRoomServiceTests.cs`
> - `tests/server/Nx.Application.Tests/MentionSendPathTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/StoreInterfaceCallerGuardTests.cs`

## Context

`StoreInterfaceCallerGuardTests.StoreInterfaceMethods_EachHaveAProductionCaller` flags any `server/Nx.Abstractions/Persistence/` interface method that no production file calls. After prompt 228, exactly one method is still excused on `s_allowList`: `INotificationOutboxStore.ListNotificationOutboxAsync`. The interface has that one method only, so the whole port, its Postgres class and its SQL constant are dead in production; only tests read them. Production writes `notification_outbox` rows in the send path and reads them for push delivery through `PostgresPushDeliveryStore.ClaimPushJobsAsync`, a different statement. Tests must observe outbox rows without the port: the in-memory tests through a double-only inspector (the `InMemoryRoutingStore.CycleOf` pattern of prompt 228), the Postgres test through the runtime-role `TenantScopedReader` that prompt 228 added (Row Level Security still applies).

## Findings

- Verified: `INotificationOutboxStore` declares only `ListNotificationOutboxAsync` — `server/Nx.Abstractions/Persistence/INotificationOutboxStore.cs:15-21`. Its only implementation is `PostgresNotificationOutboxStore` (`server/Nx.Infrastructure/Persistence/Chat/PostgresNotificationOutboxStore.cs:18`, method `:30-69`) and the double `InMemoryChatStore` (interface list `InMemoryChatStore.cs:22`, method `:722-736`). No production file references `INotificationOutboxStore` or `PostgresNotificationOutboxStore` (repo-wide grep over `*.cs`: only the files in this list plus tests), so there is no DI registration to remove.
- Verified: its SQL is `ChatSql.ListNotificationOutbox` (`ChatSql.cs:308-314`), used only by `PostgresNotificationOutboxStore.cs:40`. `SqlSmokeCatalog` and `SqlTenantIsolationGuardTests` discover constants by reflection and neither names `ListNotificationOutbox` (grep over `tests`), so no catalog edit is needed (do not touch them).
- Verified: `NotificationOutboxEntry` (`server/Nx.Domain/Chat/NotificationOutboxEntry.cs:12`) stays: production uses it in `PostgresPushDeliveryStore.cs:65,77,95,125`, `PushJob.cs:13`, `satellites/Nx.FCM/Delivery/PushDispatcher.cs:44,134` and `PushPayloadBuilder.cs:19`. The double also keeps its `_outbox` list (`InMemoryChatStore.cs:41`), filled at `:486`.
- Verified: every caller of `ListNotificationOutboxAsync`: `PostgresChatStoreIntegrationTests.cs:101` (construction of `PostgresNotificationOutboxStore`), `:182` (organization B sees nothing), `:201-204` (organization A `Assert.NotEmpty`); `ChatRoomServiceTests.cs:270-272` (single row for Bob, `RoomSeq` 1, `DirectMention`); `MentionSendPathTests.cs:60`, `:116`, `:136`, `:163` (the `_chatStore` field is an `InMemoryChatStore`, `:28,41`).
- Verified: `notification_outbox` has `ENABLE` and `FORCE ROW LEVEL SECURITY` with an organization policy (`0001_baseline.sql:551-554`, policy renamed in `0016_rename_org_to_organization.sql:43`), so a runtime-role query with no `WHERE organization_id` predicate returns only the pinned organization's rows. Columns used by the old reader: `organization_id, id, member_id, room_id, seq, reason, attempts` (`ChatSql.cs:309`).
- Verified: `tests/server/Nx.Application.Tests/TenantScopedReader.cs` exists (`QueryAsync<T>(NpgsqlDataSource runtime, OrganizationId organization, string sql, Func<NpgsqlDataReader, T> map, params object[] args)`), same namespace `Nx.Application.Tests` as the three test files.
- Verified: the guard already has `DeletedTestOnlyPorts_StayDeleted` (`StoreInterfaceCallerGuardTests.cs:63-96`, from prompt 228) with a source scan over `server satellites tests` that skips `StoreInterfaceCallerGuardTests.cs` by name, and `s_allowList` (`:21-25`) holds exactly the one entry. `StoreInterfaceScanner.Scan` takes the allow-list as a parameter and its self-test (`StoreInterfaceScanner_FlagsUncalledMethod_AndHonoursCallerAndAllowList`) exercises allow-list behaviour with local dictionaries, so the parameter stays.
- Suspected: none.

## Tasks

1. **Delete the port.** Delete `server/Nx.Abstractions/Persistence/INotificationOutboxStore.cs` and `server/Nx.Infrastructure/Persistence/Chat/PostgresNotificationOutboxStore.cs`. In `ChatSql.cs` delete only the `ListNotificationOutbox` constant (`:308-314`). Keep `NotificationOutboxEntry`.
2. **In-memory double.** In `InMemoryChatStore.cs` remove `INotificationOutboxStore,` from the base list (`:22`) and replace the `ListNotificationOutboxAsync` method (`:722-736`) by a double-only inspector with a one-line summary saying it is not a port member: `public IReadOnlyList<NotificationOutboxEntry> OutboxOf(OrganizationId organizationId)` returning, under `_gate`, a copy of `_outbox.Where(e => e.OrganizationId == organizationId)` (insertion order, no limit parameter). Drop a `using` only if it becomes unused (warnings are errors).
3. **Rewrite the in-memory call sites** keeping every assertion value identical: `ChatRoomServiceTests.cs:270-272` becomes `IReadOnlyList<NotificationOutboxEntry> outbox = _chatStore.OutboxOf(_organizationA);` (no `await`); `MentionSendPathTests.cs:60,116,136,163` become `_chatStore.OutboxOf(_organization)`. Remove `await`/`ConfigureAwait` only where the call no longer returns a task; do not drop the surrounding `async` methods' other awaits.
4. **Rewrite the Postgres test** in `PostgresChatStoreIntegrationTests.cs`: remove the `outboxStore` local (`:101`). Add a private helper `Task<IReadOnlyList<(Guid Id, MemberId Member, RoomId Room)>> OutboxRowsAsync(OrganizationId organization)` calling `TenantScopedReader.QueryAsync(_runtimeDataSource!, organization, "SELECT id, member_id, room_id FROM notification_outbox;", static r => (r.GetGuid(0), new MemberId(r.GetGuid(1)), new RoomId(r.GetGuid(2))))`. The SQL deliberately has no `WHERE organization_id`, so the assertions prove Row Level Security, not a predicate. Replace `:182` by `Assert.Empty(await this.OutboxRowsAsync(organizationB)...)` and `:201-204` by `Assert.NotEmpty(await this.OutboxRowsAsync(organizationA)...)`. Keep the existing comment about "no message text column".
5. **Empty the guard allow-list.** In `StoreInterfaceCallerGuardTests.cs` set `s_allowList` to an empty dictionary (`new(StringComparer.Ordinal)`), keep the scanner, its self-test and the stale-entry check unchanged, and update the class and field comments (dead ports are deleted, not excused). Add `[Fact] StoreInterfaceCallerAllowList_IsEmpty` asserting `Assert.True(s_allowList.Count == 0, "...delete the dead method, its SQL and its double member instead of allow-listing it: " + string.Join(", ", s_allowList.Keys))`. Keep the scanner's `allowList` parameter: the self-test needs it.
6. **Extend `DeletedTestOnlyPorts_StayDeleted`** (do not add a second test for the same purpose):
   - `Assert.Null(typeof(Nx.Abstractions.Persistence.Push.IPushDeliveryStore).Assembly.GetType("Nx.Abstractions.Persistence.INotificationOutboxStore"))`.
   - `Assert.False(File.Exists(...))` for `server/Nx.Abstractions/Persistence/INotificationOutboxStore.cs` and `server/Nx.Infrastructure/Persistence/Chat/PostgresNotificationOutboxStore.cs` (use `RepositoryLayout.Root`).
   - Extend the existing source scan (it already skips this file by name) so a file also fails when it contains `INotificationOutboxStore`, `PostgresNotificationOutboxStore` or `ListNotificationOutbox` (the last also catches `ListNotificationOutboxAsync` and `ChatSql.ListNotificationOutbox`). Keep the existing `ListActiveDevicesAsync` / `GetCycleAsync` / constant checks.
   - Keep production use of the entry type alive: assert the text of `server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs` contains `NotificationOutboxEntry` (so nobody "cleans up" the live claim path).

## Constraints

- Skills: `do-not-do`, `review-gates`, `testing`, `csharp-aot`. Hand-written SQL only, no Dapper/ORM. Explicit types (no `var`), `this.` on instance members, 2-line license header on any new file (none expected).
- Plausible wrong fix 1: deleting `NotificationOutboxEntry`, `PostgresPushDeliveryStore.ClaimPushJobsAsync` or `notification_outbox` writes in the send path. Only the read port, its Postgres class and `ChatSql.ListNotificationOutbox` go.
- Plausible wrong fix 2: keeping `ListNotificationOutboxAsync` on `InMemoryChatStore` "so tests compile". The double must not implement a deleted port member; use `OutboxOf`.
- Plausible wrong fix 3: rewriting the Postgres assertions through the admin connection (`AdminScalarAsync`/`ExecAdminAsync`). That bypasses Row Level Security and silently weakens the cross-organization check. Use `TenantScopedReader` (runtime role) with no organization predicate.
- Plausible wrong fix 4: leaving a one-entry allow-list or adding a new entry to make the guard pass. The guard must have zero entries.
- Plausible wrong fix 5: adding a line-count or file-size test for any touched file (owner decision), or editing `SqlSmokeCatalog.cs`, a migration, a contract or a `.csproj`.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -nE "INotificationOutboxStore|PostgresNotificationOutboxStore|ListNotificationOutbox" -- server satellites tests ':!tests/architecture/Nx.Architecture.Tests/StoreInterfaceCallerGuardTests.cs'` prints nothing, while `NotificationOutboxEntry` still exists and `PostgresPushDeliveryStore.cs` still uses it.
- [ ] `StoreInterfaceCallerGuardTests.s_allowList.Count == 0`; `StoreInterfaceCallerAllowList_IsEmpty`, `StoreInterfaceMethods_EachHaveAProductionCaller`, the scanner self-test, `PushDevice_HasNoLastSuccessTracking`, `InboundEventRecord_HasNoReceivedAtMember` and the extended `DeletedTestOnlyPorts_StayDeleted` pass. Temporarily re-adding an `INotificationOutboxStore` interface file under `server/Nx.Abstractions/Persistence/` (or a `ListNotificationOutboxAsync` member anywhere under `server`, `satellites` or `tests`) makes `DeletedTestOnlyPorts_StayDeleted` fail; confirm once, then revert.
- [ ] `ChatRoomServiceTests` (mention outbox test, single row: `MemberId == _bob`, `RoomSeq == 1`, `Reason == NotificationReason.DirectMention`) and every `MentionSendPathTests` outbox assertion pass with unchanged expected values, now read through `InMemoryChatStore.OutboxOf`.
- [ ] CI-only (Docker): `PostgresChatStoreIntegrationTests.ChatStore_EnforcesConcurrencyGaplessSeq_Idempotency_VietnameseFts_AndTwoOrganizationIsolation` passes: organization B's unfiltered `notification_outbox` read is empty and organization A's is non-empty. Listed by name in the PR body as not run locally.
- [ ] `git diff --stat` touches only `Declared paths`; no `contracts/`, `.csproj`, migration or `SqlSmokeCatalog.cs`.
- [ ] All Verification commands that can run without Docker exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet build tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~ChatRoomServiceTests|FullyQualifiedName~MentionSendPathTests"
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
```

The Testcontainers class cannot start without Docker; the last command proves it compiles. CI runs it.

## Out of scope

- `NotificationOutboxEntry`, `PostgresPushDeliveryStore`, `PushSql`, the `notification_outbox` table and its writers, `satellites/Nx.FCM`.
- Any new production read method, wire contract, migration, golden manifest, `.csproj`, `SqlSmokeCatalog.cs`, `ui/`, `client/`, `app/`, `wasm/`.
- Removing the `allowList` parameter of `StoreInterfaceScanner.Scan` (the self-test depends on it).
