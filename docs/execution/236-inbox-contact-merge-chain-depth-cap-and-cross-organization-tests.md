# 236 — Lock the contact merge-chain depth cap and cross-organization fail-closed behaviour with CI integration tests

> **Coordinator decisions (binding):**
> - Dev phase: no wire, contract or migration change; `WireProtocol.Version` stays 1; golden manifests untouched.
> - Do not touch any path in `inflight.txt`; the one Declared path below is not in it.
> - Owner decision: no line-count pin, cap or budget in any test.
> - The executor has no Docker: Testcontainers/PostgreSQL tests run only in CI; they must compile locally and the PR body must say so. Never skip or weaken a test, never write "Org", never prefix a C# type with `Nx`.

> **Type:** test
> **Scope:** `server/omnichannel` (inbox contact merge-chain resolution, `InboxQuerySql.ResolveContact` and `InboxQuerySql.GetContactProfile`) — integration tests only
> **Depends on:** 232 (merged; the fused `GetContactProfile` and the shared `ResolveChain` fragment exist on master)
> **Declared paths:**
> - `tests/server/Nx.Application.Tests/InboxContactMergeChainIntegrationTests.cs` (new)

Not declared, do not edit: `server/**` (the SQL needs no change, see Findings), `tests/server/Nx.Application.Tests/InboxQueryStoreIntegrationTests.cs` and every other existing test file, `tests/server/Nx.Server.TestDoubles/**`, every `.csproj`, every migration, `contracts/**`, `client/**`, `app/**`, `ui/**`.

## Context

PR #312 (prompt 232) fused the contact profile read into one statement and made `ResolveContact` and `GetContactProfile` share one recursive `ResolveChain` fragment with a depth cap of 8. Review found two behaviours that no test pins: (a) what the cap does to a merged_into chain longer than 8 hops, and (b) that a `merged_into_id` pointing at a contact of another organization is never followed. Normal operation keeps chains at depth 1 (`MarkContactsMerged` re-points every contact that pointed at a source onto the survivor, `InboxQuerySql.cs:149-155`), so both situations are only reachable through corrupt or hand-edited data; that is exactly why they must be locked fail-closed.

## Findings

- Verified: the shared fragment is `WITH RECURSIVE chain AS (SELECT c.id, c.merged_into_id, 0 AS depth FROM omni_contact AS c WHERE c.organization_id = $1 AND c.id = $2 UNION ALL SELECT n.id, n.merged_into_id, chain.depth + 1 FROM omni_contact AS n JOIN chain ON n.organization_id = $1 AND n.id = chain.merged_into_id WHERE chain.depth < 8)` — `server/Nx.Infrastructure/Persistence/Omnichannel/InboxQuerySql.cs:74-84`.
- Verified: `ResolveContact` returns `SELECT id FROM chain WHERE merged_into_id IS NULL ORDER BY depth DESC LIMIT 1` (`InboxQuerySql.cs:86-89`); `GetContactProfile` builds `root` with the same predicate and joins `omni_contact ct ON ct.organization_id = $1 AND ct.id = root.id` (`InboxQuerySql.cs:92-100`). Both only ever return a chain row whose `merged_into_id IS NULL`.
- Verified (depth arithmetic, read from the SQL, not guessed): the start contact has depth 0; the recursive term runs only from rows with `depth < 8`, so rows exist for depth 0 through 8 (9 contacts = 8 hops). A root (`merged_into_id IS NULL`) at depth 8 is returned. If the real root is at depth 9 or deeper (9 or more hops), the deepest row produced (depth 8) still has a non-null `merged_into_id`, so no row satisfies `merged_into_id IS NULL` and the result is empty: `ResolveContact` yields no row (`ResolveAsync` returns `null`, `PostgresInboxQueryStore.cs:380-387`) and `GetContactProfile` yields no row, so `GetContactAsync` returns `null` (`PostgresInboxQueryStore.cs:113-117`). The cap never returns the truncated, non-root row 8 hops up; it fails closed to "not found". A merge cycle (A -> B -> A) behaves the same way (terminates at the cap, no root, `null`).
- Verified: callers that observe `ResolveContact` through the public store API: `GetContactAsync` (profile) and `UpdateContactAsync`, which calls `ResolveAsync` first and returns `null` without writing when it resolves nothing (`PostgresInboxQueryStore.cs:123-129`).
- Verified (cross-organization): the recursive term joins with `n.organization_id = $1`, so a `merged_into_id` that points at a contact id which exists only in another organization matches no row and the walk stops; the start row is the only chain row, it still has a non-null `merged_into_id`, so there is no root and the answer is `null`. No cross-organization follow is possible in the SQL: no defect found, no SQL change in this prompt. `omni_contact` has `PRIMARY KEY (organization_id, id)` and no foreign key on `merged_into_id` (`server/Nx.Infrastructure/Migrations/Scripts/0001_baseline.sql:757-773`), so such a pointer can be inserted with the admin connection, which is how the tests seed it; RLS is forced (`0001_baseline.sql:1175-1178`) and the runtime role `nx_runtime` used by the store is not `BYPASSRLS`.
- Verified: static guards already exist (`SqlTenantIsolationGuardTests.cs:101-108,110-122`, `InboxContactReadStructureTests.cs`) but only assert fragments of SQL text; no test executes a chain longer than 2 or a foreign pointer. Existing behavioural coverage to leave untouched: `InboxQueryStoreIntegrationTests.Contact_FollowsMergedIntoAndListsIdentitiesAndConversations` and `GetContact_ChainOfTwoMerges_ResolvesToRootWithOnlyTheRootsConversationsOrderedById` (`:212-255`).
- Verified: the test class pattern to copy (do not edit that file): `PostgresTestDatabase` + `SqlMigrationRunner.MigrateAsync` on an admin `NpgsqlDataSource`, an `nx_runtime` role created `IN ROLE nx_app`, and a `PostgresInboxQueryStore` on the runtime data source — `InboxQueryStoreIntegrationTests.cs:31-65`; organization seeding `INSERT INTO organization (id, slug, name, status) VALUES (...)` and an admin `ExecAsync` — `:690-710`. A direct contact insert pattern with `merged_into_id` exists in `PostgresDataSubjectIntegrationTests.cs:867-871`.
- Suspected (do not act on it): collapsing "chain too long" and "cycle" into the same `null` as "unknown contact" hides data corruption from operators. That is a product decision, out of scope; this prompt only documents and locks the present fail-closed result.

## Tasks

1. Create `tests/server/Nx.Application.Tests/InboxContactMergeChainIntegrationTests.cs`: 2-line PPN Systems Apache-2.0 header, `namespace Nx.Application.Tests;`, `[Trait("Category", "Integration")] public sealed class InboxContactMergeChainIntegrationTests : IAsyncLifetime`. Copy the `InitializeAsync`/`DisposeAsync` setup of `InboxQueryStoreIntegrationTests.cs:31-65` (admin data source, migrate, `nx_runtime` role, `PostgresInboxQueryStore _query`); only `_query` and the admin data source are needed. Add private helpers `SeedOrganizationAsync(string slug)`, `InsertContactAsync(OrganizationId organization, Guid id, string displayName, Guid? mergedInto)` (admin connection, parameterised `INSERT INTO omni_contact (organization_id, id, display_name, merged_into_id) VALUES (@o, @id, @n, @m)`), and `ChainAsync(OrganizationId organization, int hops)` that inserts `hops + 1` contacts `c0..c{hops}` where `c{i}.merged_into_id = c{i+1}`, the last one is the root (`merged_into_id` NULL, display name `"root"`), and returns the ids in order (inserting from the root backwards so every pointer target already exists). Explicit types, no `var`, `this.` on instance members.
2. Depth cap tests (each uses a fresh organization; `GetContactAsync` is `GetContactProfile`, `UpdateContactAsync` is the `ResolveContact` path):
   - `Chain_OfEightHops_ResolvesToRoot_ForBothResolvePaths`: `ChainAsync(org, 8)`; `GetContactAsync(org, c0)` returns a profile with `Id == c8` and `DisplayName == "root"`; `UpdateContactAsync(org, c0, "renamed", null, now)` returns a profile with `Id == c8` and `DisplayName == "renamed"`, and a direct admin `SELECT display_name FROM omni_contact WHERE organization_id = @o AND id = @c8` returns `"renamed"`.
   - `Chain_OfNineHops_FailsClosedToNull_ForBothResolvePaths`: `ChainAsync(org, 9)`; `GetContactAsync(org, c0)` is `null`; `UpdateContactAsync(org, c0, "renamed", null, now)` is `null` and every contact's `display_name` is unchanged (the root `c9` is still `"root"`), i.e. no row anywhere was written. Also assert `GetContactAsync(org, c1)` returns a profile with `Id == c9` (starting one contact closer makes the same chain exactly 8 hops, proving the cap counts hops from the start id, not chain length), so the 9-hop `null` is not a general failure.
   - `MergeCycle_FailsClosedToNull`: insert A -> B and B -> A in one organization; `GetContactAsync` is `null` for both ids and the call returns (no hang).
3. Cross-organization tests (admin inserts the pointers; the runtime store is asked as each organization):
   - `MergedIntoPointingAtAnotherOrganizationsContact_IsNeverFollowed`: organizations A and B. In B insert contact `foreign` with display name `"FOREIGN"` and `merged_into_id` NULL. In A insert contact `local` (display name `"local"`) with `merged_into_id = foreign.Id`. Assert `GetContactAsync(A, local)` is `null` (not the foreign profile, and not `local` itself), `UpdateContactAsync(A, local, "pwn", null, now)` is `null`, and the admin check `SELECT display_name FROM omni_contact WHERE organization_id = B AND id = foreign` is still `"FOREIGN"` and `local`'s `display_name` is still `"local"`. Also assert `GetContactAsync(B, foreign)` returns `Id == foreign` with `DisplayName == "FOREIGN"` (organization B is unaffected by A's dangling pointer) and `GetContactAsync(B, local)` is `null` (the id belongs to A).
   - `ChainThatCrossesIntoAnotherOrganizationMidWay_FailsClosedToNull`: in A insert `a0 -> a1`, where `a1.merged_into_id = foreign.Id` and `foreign` exists only in B; `GetContactAsync(A, a0)` and `GetContactAsync(A, a1)` are both `null`.
   - `SameIdInBothOrganizations_ResolvesOnlyWithinTheAskingOrganization`: insert the same `shared` id in both organizations (display names `"A-root"` and `"B-root"`, both `merged_into_id` NULL) and in A a `local -> shared` pointer; `GetContactAsync(A, local)` returns `DisplayName == "A-root"`; `GetContactAsync(B, shared)` returns `"B-root"`.
4. Run the Verification commands. Do not edit any SQL: if a CI result contradicts the Findings (for example the 9-hop chain resolves, or a foreign contact is returned), do not weaken or delete the assertion; keep the test, open the `blocked` issue with the observed value, and say so in the PR body. The fix would then be to the recursive `JOIN` / `WHERE chain.depth < 8` in `InboxQuerySql.cs` under a follow-up prompt, which would declare that path.

## Constraints

- `identity-and-deployment`, `testing`, `do-not-do`: tenant isolation is fail-closed and must be proved by a behavioural test against PostgreSQL with the non-bypass `nx_runtime` role and forced RLS, never only by asserting SQL text. Use the admin connection solely to seed corrupt pointers and to read back state.
- `csharp-aot`: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, no `System.Security.Cryptography`, no Dapper/ORM; test types do not start with `Nx`, no "Org" abbreviation anywhere (`Organization` in names).
- Wrong fix 1: "repairing" a long chain by raising the cap or by returning the last row reached. The cap exists to bound the walk; returning a non-root row would make `UpdateContactAsync` edit a merged (retired) contact. Locked result: `null`.
- Wrong fix 2: dropping `n.organization_id = $1` from the join "because the primary key already scopes it": the key is `(organization_id, id)`, so the same `id` can exist in two organizations and a pointer carries only an `id`.
- Wrong fix 3: asserting on SQL text or reflection instead of running the query, or sharing state between tests (each test seeds its own organizations; `PostgresTestDatabase` gives each class instance its own database).
- Do not add a line-count pin or cap anywhere. Do not edit `InboxQueryStoreIntegrationTests.cs` (other work may touch it; a new file avoids conflicts).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `InboxContactMergeChainIntegrationTests.Chain_OfEightHops_ResolvesToRoot_ForBothResolvePaths` passes: from `c0` of an 8-hop chain, `GetContactAsync` returns `Id == c8` and `UpdateContactAsync` renames the root `c8`.
- [ ] `Chain_OfNineHops_FailsClosedToNull_ForBothResolvePaths` passes: from `c0` of a 9-hop chain both `GetContactAsync` and `UpdateContactAsync` return `null`, no `omni_contact` row changed, while `GetContactAsync(org, c1)` returns `Id == c9`.
- [ ] `MergeCycle_FailsClosedToNull` passes (`null` for both ids of an A -> B -> A cycle, no hang).
- [ ] `MergedIntoPointingAtAnotherOrganizationsContact_IsNeverFollowed`, `ChainThatCrossesIntoAnotherOrganizationMidWay_FailsClosedToNull` and `SameIdInBothOrganizations_ResolvesOnlyWithinTheAskingOrganization` pass: a foreign `merged_into_id` yields `null` for `GetContactAsync` and `UpdateContactAsync`, the foreign contact's `display_name` is unchanged, and an organization-B read of its own contact is unaffected.
- [ ] These tests are CI-only (Docker); locally the test project builds. The PR body states that the executor had no Docker and lists the eight behaviours asserted.
- [ ] No file other than the Declared path changed; no `server/**`, contract, manifest or migration change; `WireProtocol.Version` stays 1.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(The new class is `Category=Integration` and runs in CI with PostgreSQL; locally it must compile.)

## Out of scope

- Any change to `InboxQuerySql.cs`, `PostgresInboxQueryStore.cs`, the depth cap value, cycle detection, or distinguishing "chain too long" from "not found" in the result.
- Merge write paths (`MergeContactsAsync`, `MarkContactsMerged`), adding a foreign key or check constraint on `merged_into_id` (a migration), logging/alerting on corrupt chains, and every Chat file.
- Editing existing test files, including `InboxQueryStoreIntegrationTests.cs` and `SqlTenantIsolationGuardTests.cs`.
