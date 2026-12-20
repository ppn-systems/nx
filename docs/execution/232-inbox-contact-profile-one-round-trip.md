# 232 — Read an inbox contact profile in one deferred round trip (fused resolve + contact + conversation ids)

> **Coordinator decisions (binding):**
> - Dev phase: no wire, contract or migration change; `WireProtocol.Version` stays 1; golden manifests untouched.
> - Do not touch any path in `inflight.txt`; none of the Declared paths below is in it. Do not edit `ChatSql*.cs`, `InMemoryChatStore*.cs`, `PostgresRoutingSettingsStore.cs`, `SqlSmokeCatalog.cs` or any Chat file.
> - Owner decision: no line-count pin, cap or budget in any test; lock the design with structural tests and behaviour tests only.
> - The executor has no Docker: Testcontainers integration tests run only in CI; they must compile locally and the PR body must say so. Never skip or weaken a test, never write "Org", never prefix a C# type with `Nx`.

> **Type:** perf
> **Scope:** `server/omnichannel` (inbox read path: `IInboxQueryStore.GetContactAsync`) + architecture and CI round-trip tests
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Omnichannel/InboxQuerySql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboxQueryStore.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelDeferredSessionAdoptionIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/InboxQueryStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/InboxContactReadStructureTests.cs` (new)
>
> Not declared, do not edit: `server/Nx.Abstractions/**`, `server/Nx.Application/**`, `server/Nx.Handlers/**`, `server/Nx.Domain/**`, `contracts/**`, `client/**`, `app/**`, `ui/**`, `tests/server/Nx.Application.Tests/SqlSmokeCatalog.cs`, `tests/server/Nx.Server.TestDoubles/**`, every Chat file, every `.csproj`, every migration.

## Context

Audit of the omnichannel inbox read paths: the conversation list and summary reads are already one deferred statement each (`PostgresConversationStore.cs:58-90,93-117`, `InboxQuerySql.cs` `GetRows` with a `LATERAL` tag aggregate, so there is no N+1 in list mapping), the bulk row load (`GetRowsAsync`) and the visibility filter are single deferred statements (`PostgresInboxQueryStore.cs:40-61,64-99`). The one inbox read that is still a chain of dependent round trips is the contact profile: `GetContactAsync` opens a non-deferred session (BEGIN and the tenant pin as two separate turns) and then runs three sequential statements, resolve-merge-chain, load contact, list conversation ids (`PostgresInboxQueryStore.cs:102-109,357-431`). It runs on every contact panel open (`InboxService.GetContactAsync`), before every contact edit (`InboxService.UpdateContactAsync`) and in the inbound fan-out after a detected phone change (`InboundMessageFanOut.PublishContactAsync`). The three statements depend on each other only through the resolved root id, which a recursive CTE can feed into one statement, so the whole read fits in the deferred first command (pin + statement in one `NpgsqlBatch`, one turn).

## Findings

- Verified: `GetContactAsync` uses `OrganizationDbSession.OpenAsync` (non-deferred) and calls `ReadProfileAsync` — `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboxQueryStore.cs:102-109`. `OpenAsync` costs BEGIN plus a separate pin command before the caller's first statement — `server/Nx.Infrastructure/Persistence/OrganizationDbSession.cs:63-86`, whereas the deferred session sends pin and first command in one batch — `OrganizationDbSession.cs:135-150`.
- Verified: `ReadProfileAsync` = `ResolveAsync` (`InboxQuerySql.ResolveContact`) then `GetContact` then `ListContactConversationIds`, three sequential commands — `PostgresInboxQueryStore.cs:366-431`; SQL at `InboxQuerySql.cs:73-97` (resolve returns the root with `merged_into_id IS NULL`, `ORDER BY depth DESC LIMIT 1`, chain depth capped at 8; `GetContact` selects `id, display_name, provider_display_name, COALESCE(phone,''), phone_source, avatar_object_id, updated_at`; conversation ids `ORDER BY id`).
- Verified: `ReadProfileAsync` is also used by `UpdateContactAsync` and `TryMergeAsync` inside a write transaction that already holds locks and has resolved the id (`PostgresInboxQueryStore.cs:139,291`); those keep it unchanged. Only `GetContactAsync` (read-only, no commit) is converted.
- Verified: callers of `GetContactAsync`: `InboxService.cs:86,127` and `InboundMessageFanOut.cs:128`; the contract is `Task<ContactProfile?> GetContactAsync(OrganizationId, Guid, CancellationToken)` (`IInboxQueryStore.cs:53`) and returns `null` for an unknown id or another organization's id (`InboxQueryStoreIntegrationTests.cs:95,229`).
- Verified: existing correctness coverage that must keep passing untouched: `InboxQueryStoreIntegrationTests.Contact_FollowsMergedIntoAndListsIdentitiesAndConversations` (merged id resolves to the survivor, one conversation, unknown id gives null; `:212-232`), the phone-detection and cross-organization tests (`:92-134`).
- Verified: statement-level guard `SqlTenantIsolationGuardTests.OmniInboxQueryStatements_AreScopedByOrganization_AndNotAllowlisted` lists the inbox constants by name (`SqlTenantIsolationGuardTests.cs:99-122`); `SqlPlaceholderGuardTests` and `SqlSmokeCatalog.Load()` enumerate every `*Sql` constant by reflection, so a new constant is covered automatically and needs parameters PostgreSQL can infer (`$1 = organization_id`, `$2 = c.id` both infer as `uuid`) — `SqlSmokeCatalog.cs:45-70`.
- Verified: existing round-trip pattern in the file this prompt extends: `PgTurnCountingRelay` via `MeasureTurnsAsync` (warm up, five repeats must be equal) and `ReferenceOpenAsync`/`ReferenceDeferredAsync` — `OmnichannelDeferredSessionAdoptionIntegrationTests.cs:465-510`; the fixture seeds `_conversation` and exposes `_stores.Conversations.GetConversationAsync` (single deferred statement, `GetConversation_DeferredStore_SavesOneRoundTripVersusOpenAsync` at `:121-130`) and `_inbox` (`PostgresInboxQueryStore`, `:57,79`).
- Suspected (do not act on it): `InboxService.UpdateContactAsync` reads the profile (`GetContactAsync`) and then `UpdateContactAsync` resolves again before updating (`InboxService.cs:127-139`, `PostgresInboxQueryStore.cs:123`); removing that duplicate read would change the NotFound/visibility ordering and is excluded.

## Tasks

1. **New fused statement.** In `InboxQuerySql.cs`:
   - Extract the recursive chain (the `WITH RECURSIVE chain AS (...)` block of `ResolveContact`) into `private const string ResolveChain = """..."""` WITHOUT the trailing `SELECT`, and rebuild `ResolveContact` as an interpolated raw string `$"""{ResolveChain} SELECT id FROM chain WHERE merged_into_id IS NULL ORDER BY depth DESC LIMIT 1;"""` so its executed text stays semantically identical (the existing `ResolveContact` tests and `UpdateContactAsync`/merge keep using it).
   - Add `internal const string GetContactProfile` (comment: `$1 organization, $2 contact id (any id on a merge chain)`): `{ResolveChain}, root AS (SELECT id FROM chain WHERE merged_into_id IS NULL ORDER BY depth DESC LIMIT 1) SELECT ct.id, ct.display_name, ct.provider_display_name, COALESCE(ct.phone, ''), ct.phone_source, ct.avatar_object_id, ct.updated_at, COALESCE((SELECT array_agg(v.id ORDER BY v.id) FROM omni_conversation AS v WHERE v.organization_id = $1 AND v.contact_id = ct.id), ARRAY[]::uuid[]) FROM root JOIN omni_contact AS ct ON ct.organization_id = $1 AND ct.id = root.id;` (columns 0-6 identical in order to `GetContact`, column 7 the conversation ids ordered by id). Every table is filtered by `organization_id = $1`. Because `ResolveChain` is followed by `, root AS (...)`, make the fragment end exactly at the closing parenthesis of the `chain` CTE definition.
2. **Rewrite `GetContactAsync`** in `PostgresInboxQueryStore.cs` (signature and null semantics unchanged): `OrganizationDbSession.OpenDeferredAsync`, `CreateFirstCommand(InboxQuerySql.GetContactProfile)` with `organizationId.Value`, `contactId`, `ExecuteFirstReaderAsync`; if `ReadAsync` is false return `null`; otherwise map columns 0-6 exactly like `ReadProfileAsync` (`GetString`, `GetInt16`, `ReadNullableGuidAsync(5)`, `GetFieldValueAsync<DateTimeOffset>(6)`) and column 7 with `GetFieldValueAsync<Guid[]>(7, ct)` (same technique as `OmnichannelDataReaderMapper.cs:56`), producing the same `ContactProfile` (`ConversationIds` = the array). No `CommitAsync` (read-only, same as before). `ReadProfileAsync`, `ResolveAsync` and the `GetContact` / `ListContactConversationIds` constants stay for `UpdateContactAsync` and `TryMergeAsync`.
3. **Guard test.** `SqlTenantIsolationGuardTests.cs`: add `(typeof(InboxQuerySql), nameof(InboxQuerySql.GetContactProfile))` to the `inboxStatements` array of `OmniInboxQueryStatements_AreScopedByOrganization_AndNotAllowlisted`; add a new fact `GetContactProfile_EveryTableReadIsOrganizationScoped` asserting the constant contains `omni_conversation AS v WHERE v.organization_id = $1` and `ON ct.organization_id = $1` (case-sensitive `Assert.Contains` on the exact fragments you wrote).
4. **Architecture tests** — new `tests/architecture/Nx.Architecture.Tests/InboxContactReadStructureTests.cs` (`InboxContactReadStructureTests`, `RepositoryLayout.Root` + a small local `Body(source, method)` slicer copied from `ChatReadPathStructureTests.cs:84-100`, which you must not edit; the Omnichannel persistence directory is `server/Nx.Infrastructure/Persistence/Omnichannel`):
   - `GetContactAsync_IsOneDeferredStatement`: body of `GetContactAsync` in `PostgresInboxQueryStore.cs` contains `OpenDeferredAsync` and `CreateFirstCommand(InboxQuerySql.GetContactProfile)` and contains none of `.OpenAsync(`, `ReadProfileAsync(`, `ResolveAsync(`, `new NpgsqlCommand(`, `NpgsqlCommand ` (so the old chained path cannot come back).
   - `UpdateAndMerge_StillShareTheTransactionalProfileRead`: bodies of `UpdateContactAsync` and `TryMergeAsync` still contain `ReadProfileAsync(` (the in-transaction read is intentionally kept).
   - `GetContactProfile_FusesResolveAndConversationIds`: reflection on `Nx.Infrastructure.Persistence.Omnichannel.InboxQuerySql` (non-public static field `GetContactProfile`, found through `RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Infrastructure")`) text contains `WITH RECURSIVE`, `omni_conversation` and `array_agg`, and `ResolveContact` still contains `WITH RECURSIVE` (the two share the chain fragment).
5. **Round-trip test (CI, Docker)** — add to `OmnichannelDeferredSessionAdoptionIntegrationTests.cs` (keep every existing test unchanged): `GetContact_DeferredStore_CostsSameTurnsAsAnySingleDeferredRead`: take `Guid contact = (await _stores.Conversations.GetConversationAsync(_organizationA, _conversation))!.ContactId`; `int contactTurns = await this.MeasureTurnsAsync(async () => _ = await _inbox.GetContactAsync(_organizationA, contact))`; `int singleTurns = await this.MeasureTurnsAsync(async () => _ = await _stores.Conversations.GetConversationAsync(_organizationA, _conversation))`; assert `contactTurns == singleTurns` (old code: three extra statements plus the non-deferred open, so strictly greater) and write both numbers with `ITestOutputHelper` if the class already has one, else rely on the assertion message `$"contact={contactTurns} single={singleTurns}"`. No absolute turn number is guessed.
6. **Correctness tests (CI, Docker)** — add to `InboxQueryStoreIntegrationTests.cs` (existing tests unchanged), reusing `SeedFixtureAsync`, `_stores`, `ExecAsync` as the neighbouring merge test does:
   - `GetContact_ChainOfTwoMerges_ResolvesToRootWithOnlyTheRootsConversationsOrderedById`: contacts A, B, C; set `A.merged_into_id = B` and `B.merged_into_id = C` with `ExecAsync`; assert `GetContactAsync(organization, A)` and `(…, B)` both return `Id == C`, `ConversationIds` equal to C's conversation ids sorted ascending (seed at least two conversations for C, none for A/B are required), and `DisplayName`/`Phone`/`PhoneSource`/`AvatarObjectId`/`UpdatedAt` equal to what `GetContactAsync(organization, C)` returns.
   - `GetContact_ContactWithoutConversations_ReturnsEmptyConversationIds`: a contact row with no conversation returns a non-null profile with `ConversationIds` empty (not null); another organization asking for the same id gets `null`.
7. Run the Verification commands. A compile error in a file outside Declared paths is a blocker issue, not an ad-hoc edit.

## Constraints

- `identity-and-deployment` / `omnichannel`: the statement keeps `organization_id` on every table and runs only after the deferred session pinned the tenant (pin and statement are one `NpgsqlBatch`; `ExecuteFirstReaderAsync` verifies the pin). RLS stays forced; add no cross-organization-reachable query.
- `csharp-aot`: 2-line PPN Systems Apache-2.0 header on the new file, explicit types (no `var`), `this.` on instance members, hand-written `NpgsqlDataReader` mapping, no Dapper/ORM, no `System.Security.Cryptography` in `server/`.
- Wrong fix 1: dropping `ResolveContact`/`GetContact`/`ListContactConversationIds` or converting `UpdateContactAsync`/`TryMergeAsync` to the fused statement. Those run inside write transactions with locks and a retry loop; keep them as they are.
- Wrong fix 2: batching the three old statements in an `NpgsqlBatch`. The second and third statement need the resolved root id from the first, so a batch cannot express the dependency; fold the resolution into SQL instead.
- Wrong fix 3: caching profiles or skipping the merge-chain resolution. Results must stay identical and authorization-fresh; only the number of round trips changes.
- Do not add or pin any file line-count budget in any test (owner decision).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `PostgresInboxQueryStore.GetContactAsync` opens a deferred session and runs only `InboxQuerySql.GetContactProfile`; it no longer calls `OpenAsync`, `ReadProfileAsync` or `ResolveAsync` (`InboxContactReadStructureTests.GetContactAsync_IsOneDeferredStatement` passes); `UpdateContactAsync` and `TryMergeAsync` still call `ReadProfileAsync` (`UpdateAndMerge_StillShareTheTransactionalProfileRead` passes).
- [ ] `InboxQuerySql.GetContactProfile` exists, shares the recursive chain with `ResolveContact`, and scopes `omni_contact` and `omni_conversation` by `organization_id = $1` (`InboxContactReadStructureTests.GetContactProfile_FusesResolveAndConversationIds` and `SqlTenantIsolationGuardTests.GetContactProfile_EveryTableReadIsOrganizationScoped` pass; `SqlPlaceholderGuardTests` and the SQL smoke run, which enumerate it automatically, still pass).
- [ ] CI-only: `OmnichannelDeferredSessionAdoptionIntegrationTests.GetContact_DeferredStore_CostsSameTurnsAsAnySingleDeferredRead` passes (a contact profile costs exactly the turns of one deferred single-statement read).
- [ ] CI-only: `GetContact_ChainOfTwoMerges_ResolvesToRootWithOnlyTheRootsConversationsOrderedById` and `GetContact_ContactWithoutConversations_ReturnsEmptyConversationIds` pass, and the pre-existing `Contact_FollowsMergedIntoAndListsIdentitiesAndConversations`, the phone-detection and cross-organization inbox tests still pass unmodified.
- [ ] `WireProtocol.Version` stays 1; no file under `contracts/` or `tests/contracts/` changed; no migration added.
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

- The duplicate read in `InboxService.UpdateContactAsync` (profile read, then resolve again in the store), `ReadProfileAsync` inside write transactions, and contact merge write paths.
- Routing, tag, quick-reply and message-action stores, the routing settings store and `InMemoryRoutingStore` (in flight), any Chat read path, caching, indexes, migrations, and any wire contract, client or UI change.
