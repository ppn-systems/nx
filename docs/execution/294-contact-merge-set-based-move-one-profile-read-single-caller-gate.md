# 294 — Omnichannel contact merge moves rows set-based, contact profile read in one statement, one caller gate

> **Type:** perf
> **Scope:** `server/omnichannel` (`Nx.Infrastructure` inbox SQL and store, `Nx.Application` caller gates) plus tests
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Omnichannel/InboxQuerySql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboxQueryStore.cs`
> - `server/Nx.Application/Omnichannel/Tags/ConversationAccess.cs`
> - `server/Nx.Application/Omnichannel/CallerAccessGuard.cs`
> - `server/Nx.Application/Omnichannel/Routing/RoutingAccessGuard.cs`
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`
> - `tests/server/Nx.Application.Tests/SqlSmokeCatalog.cs` (only if PostgreSQL cannot infer a parameter type of the new statement; see task 4)
> - `tests/server/Nx.Application.Tests/InboxQueryStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelCallerGateTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelContactAndGateStructureTests.cs` (new)

## Context

Standing owner request: refactor toward DDD/SOLID, optimise performance, delete dead code, and lock everything with tests. A survey of `server/Nx.Application/Omnichannel` and `server/Nx.Infrastructure/Persistence/Omnichannel` (prompts 268, 277, 281 and 283 already moved the outbound, quick-reply and tag rules to Domain, fused the escalation, merge-resolve and cycle-refill statements, and fused the connector command claim, and are not repeated) found that the tag store, routing engine, auto-assign store and conversation list are already set-based and pass-cached, and found no provably unreferenced SQL constant or port member today. It did find three provable leftovers. (A) Reading a contact profile inside a write transaction still takes three statements although one fused statement already exists. (B) A contact merge runs three statements per source contact (move identities, move conversations, insert the merge-log row) instead of one for all sources. (C) The "active caller holding permission X" gate exists as three byte-identical copies. Behaviour is identical, `organization_id` stays in every predicate and row-level security stays forced, the Zalo account access model is untouched, no schema change (latest migration is `0023_storage_object_key_index.sql`; none is added), no wire change, `WireProtocol.Version` stays 1.

## Findings

- Verified: `ReadProfileAsync` (the shared transactional profile read of `UpdateContactAsync` and `TryMergeAsync`) runs three statements: `ResolveAsync` (`InboxQuerySql.ResolveContact`), then `InboxQuerySql.GetContact`, then `InboxQuerySql.ListContactConversationIds` — `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboxQueryStore.cs:416-481`.
- Verified: both callers pass an id that is already a root, so the leading resolve is redundant: `UpdateContactAsync` resolves the root itself first (`:146-151`) and then calls `ReadProfileAsync(session, organizationId, id, ct)` (`:162`); `TryMergeAsync` passes `survivorId`, a root by construction (`:319`). `UpdateContactAsync` therefore issues resolve, update, then the three profile statements (5 statements); the merge ends with the same three.
- Verified: `InboxQuerySql.GetContactProfile` already resolves the chain, reads the profile row and aggregates the conversation ids in one statement (`array_agg(v.id ORDER BY v.id)` over `omni_conversation` scoped by `v.organization_id = $1`, chain walk scoped by `n.organization_id = $1`) and its column order is exactly what `ReadProfileAsync` reads (id, display name, provider name, phone, phone source, avatar, updated at, conversation ids) — `server/Nx.Infrastructure/Persistence/Omnichannel/InboxQuerySql.cs:117-125`; it is already used by the read path `GetContactAsync` (`PostgresInboxQueryStore.cs:102-132`).
- Verified: `InboxQuerySql.GetContact` and `InboxQuerySql.ListContactConversationIds` (`InboxQuerySql.cs:127-138`) are used only by `ReadProfileAsync` (`PostgresInboxQueryStore.cs:434,456`); the only other mentions are the two names in the statement list `SqlTenantIsolationGuardTests.OmniInboxQueryStatements_AreScopedByOrganization_AndNotAllowlisted` (`tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs:136-137`). `ResolveContact` stays (used by `UpdateContactAsync` through `ResolveAsync`).
- Verified: `TryMergeAsync` re-points rows with a per-source loop: for each source root it runs `MoveAsync(... MoveIdentitiesToSurvivor ...)`, `MoveAsync(... MoveConversationsToSurvivor ...)` and one `InsertMergeLog` command with a fresh `Guid.CreateVersion7()` — `PostgresInboxQueryStore.cs:263-280`; up to `InboxService.MaxMergeSources = 10` sources (`server/Nx.Application/Omnichannel/Inbox/InboxService.cs:21`), so up to 30 sequential statements inside the merge transaction, while the phone fill and the merged-into marking after the loop are already one statement each over `ANY($2::uuid[])` (`:282-298`, `InboxQuerySql.cs:175-195`).
- Verified: the three statements are `MoveIdentitiesToSurvivor` (`UPDATE omni_channel_identity ... WHERE organization_id = $1 AND contact_id = $2 RETURNING id`), `MoveConversationsToSurvivor` (same on `omni_conversation`) and `InsertMergeLog` (`INSERT INTO omni_contact_merge_log (organization_id, id, survivor_id, merged_id, actor_member_id, identity_ids, conversation_ids, created_at) VALUES ($1..$8)`) — `InboxQuerySql.cs:160-173,197-201`. Their only callers are those lines of `TryMergeAsync` (a repository search of `server/` and `tests/` for the three names finds nothing else). The log table is append-only with forced row-level security (`server/Nx.Infrastructure/Migrations/Scripts/0006_omni_contact_merge_log.sql:25-34`); its `(organization_id, id)` key and the two composite foreign keys to `omni_contact` do not change.
- Verified: existing tests that pin the merge and must keep passing: `InboxQueryStoreIntegrationTests.MergeContacts_MovesIdentitiesAndConversations_TagsAndNotesFollowConversation` (`:317-348`), the log assertions at `:404-409`, `:450` (`cardinality(identity_ids) = 1 AND conversation_ids = ARRAY['{c2}']::uuid[]`) and `:496`; structure tests `OmnichannelRoundTripStructureTests.ContactMerge_ResolvesInOneSetBasedStatement` (two `ResolveManyAsync(` calls, no `ResolveAsync(`, still contains `ReadProfileAsync(` in `TryMergeAsync`) and `InboxContactReadStructureTests.UpdateAndMerge_StillShareTheTransactionalProfileRead` (both bodies still call `ReadProfileAsync(`) — `tests/architecture/Nx.Architecture.Tests/OmnichannelRoundTripStructureTests.cs:51-71`, `InboxContactReadStructureTests.cs:34-41`. Keep `ReadProfileAsync` as the shared helper name and keep it called from both bodies.
- Verified: every `const string` on a `*Sql` type is auto-discovered and must contain `organization_id`, and the smoke runner prepares each statement against PostgreSQL, using `SqlSmokeCatalog.ExplicitParameterTypes` for parameters PostgreSQL cannot infer — `tests/server/Nx.Application.Tests/SqlSmokeCatalog.cs:36-45,48-76` (executors have no Docker, so the new statement must carry an explicit cast on every parameter; see task 4).
- Verified: the caller gate exists three times with the same body (`OrganizationMemberValidator.GetActiveCallerAsync`; null gives `OpStatus.Unauthorized`; `context.Permissions.HasPermission(permission) ? Ok : Forbidden`): `CallerAccessGuard.GateAsync` (`server/Nx.Application/Omnichannel/CallerAccessGuard.cs:70-80`), `RoutingAccessGuard.GateAsync` (`server/Nx.Application/Omnichannel/Routing/RoutingAccessGuard.cs:28-38`) and the static `ConversationAccess.GateAsync` (`server/Nx.Application/Omnichannel/Tags/ConversationAccess.cs:18-33`, used by `InboxService`, `TagService`, `QuickReplyService`). `RoutingAccessGuard` is constructed in `server/Nx.Host/Composition/OmnichannelComposition.cs:150` and in tests (`RoutingServiceComposer.cs:27`, `RoutingSweepSnapshotTests.cs:320`) and `CallerAccessGuard` in `OmnichannelServiceComposer.cs:32` and `OmnichannelServiceTests.cs:998`; `OmnichannelApplicationStructureTests` lists `Routing/RoutingAccessGuard.cs` and `CallerAccessGuard.cs` in `s_serviceFiles` (`:36-51`). So both classes and their constructors stay (the Host composition root is outside this prompt); only the duplicated body goes.
- Suspected (not part of this prompt, do not act): `SendChannelMessageAsync` reads the account routing settings twice for a non-assigner replying to an unassigned conversation (`CallerAccessGuard.CanSeeAsync` then `IsFirstReplierClaimEnabledAsync`, `OutboundMessageService.cs:93,119`); `InboundMessageFanOut.PublishContactAsync` re-reads the conversation only to get its `ContactId` (`InboundMessageFanOut.cs:112-117`) on the rare phone-change path. Both are single extra reads on narrow paths and need a measurement before a change.

## Tasks

### A. Transactional contact profile read in one statement

1. `PostgresInboxQueryStore.ReadProfileAsync`: replace the three statements by one `NpgsqlCommand` over `InboxQuerySql.GetContactProfile` on `session.Connection` / `session.Transaction` with parameters organization id and contact id (the same two parameters `GetContactAsync` passes). Read the single row exactly as `GetContactAsync` does (`reader.GetGuid(0)`, `GetString(1)`, `GetString(2)`, `GetString(3)`, `GetInt16(4)`, `ReadNullableGuidAsync(5)`, `GetFieldValueAsync<DateTimeOffset>(6)`, `GetFieldValueAsync<Guid[]>(7)`), return `null` when there is no row. Delete the leading `ResolveAsync` call and the two removed statements' code; keep the method name and signature. `ResolveAsync` stays (still used by `UpdateContactAsync`). No LINQ in the new code beyond what the file already uses.
2. `InboxQuerySql.cs`: delete `GetContact` and `ListContactConversationIds`. Do not touch `ResolveContact`, `ResolveContacts`, `GetContactProfile` or the nested `MergeChainCap` class.
3. `SqlTenantIsolationGuardTests.OmniInboxQueryStatements_AreScopedByOrganization_AndNotAllowlisted`: remove the two deleted names from `inboxStatements` and add `nameof(InboxQuerySql.MoveSourcesToSurvivor)` (task 4).

### B. Contact merge moves rows and writes the merge log in one statement

4. `InboxQuerySql.cs`: delete `MoveIdentitiesToSurvivor`, `MoveConversationsToSurvivor` and `InsertMergeLog`; add one statement `internal const string MoveSourcesToSurvivor` (with a comment naming the parameters: `$1` organization, `$2` source roots, `$3` survivor, `$4` actor, `$5` now, `$6` one merge-log id per source root, positionally parallel to `$2`). Shape (write every parameter with the cast shown; keep `organization_id = $1` without a cast in each `WHERE` so the existing text guards match):
   ```
   WITH src AS (
       SELECT s.root_id, s.log_id
       FROM unnest($2::uuid[], $6::uuid[]) AS s(root_id, log_id)),
   moved_identity AS (
       UPDATE omni_channel_identity AS i
       SET contact_id = $3::uuid
       FROM src
       WHERE i.organization_id = $1 AND i.contact_id = src.root_id
       RETURNING i.id, src.root_id),
   moved_conversation AS (
       UPDATE omni_conversation AS c
       SET contact_id = $3::uuid
       FROM src
       WHERE c.organization_id = $1 AND c.contact_id = src.root_id
       RETURNING c.id, src.root_id),
   logged AS (
       INSERT INTO omni_contact_merge_log
           (organization_id, id, survivor_id, merged_id, actor_member_id, identity_ids, conversation_ids, created_at)
       SELECT $1::uuid, src.log_id, $3::uuid, src.root_id, $4::uuid,
              COALESCE((SELECT array_agg(mi.id ORDER BY mi.id) FROM moved_identity AS mi WHERE mi.root_id = src.root_id), ARRAY[]::uuid[]),
              COALESCE((SELECT array_agg(mc.id ORDER BY mc.id) FROM moved_conversation AS mc WHERE mc.root_id = src.root_id), ARRAY[]::uuid[]),
              $5::timestamptz
       FROM src
       RETURNING 1)
   SELECT mc.id FROM moved_conversation AS mc ORDER BY mc.id;
   ```
   A source with no identities or conversations still gets its log row (as today). If PostgreSQL's prepare in `SqlPrepareSmokeIntegrationTests` cannot infer a type, add an `ExplicitParameterTypes` entry `["InboxQuerySql.MoveSourcesToSurvivor"] = ["uuid", "uuid[]", "uuid", "uuid", "timestamptz", "uuid[]"]` in `SqlSmokeCatalog.cs`; otherwise do not edit that file.
5. `PostgresInboxQueryStore.TryMergeAsync`: replace the `foreach (Guid sourceRoot in sourceRoots)` block with: build `Guid[] logIds` (one `Guid.CreateVersion7()` per entry of `sourceRoots`, same order), run one `NpgsqlCommand` over `InboxQuerySql.MoveSourcesToSurvivor` with parameters in the order `$1..$6` (organization, `sourceRoots`, `survivorId`, `actorMemberId.Value`, `now`, `logIds`), read the returned conversation ids into `movedConversations` (a `List<Guid>`; `MergeContactsOutcome.MovedConversationIds` keeps its type). Everything after it (`FillSurvivorPhone`, `MarkContactsMerged`, audit entry with ids and counts only, `ReadProfileAsync`, commit) stays as is, as does everything before it (`ResolveManyAsync` plan, lock, re-resolve, retry on a changed root). Delete the private `MoveAsync` helper.

### C. One caller gate

6. `ConversationAccess.GateAsync` stays the single implementation (it is `internal static` in the same assembly). `CallerAccessGuard.GateAsync` becomes `=> ConversationAccess.GateAsync(_memberDirectory, context, permission, ct);` and `RoutingAccessGuard.GateAsync` becomes `=> ConversationAccess.GateAsync(_members, context, permission, ct);` (add `using Nx.Application.Omnichannel.Tags;`; drop any `using` that becomes unused; keep the XML summaries; keep `ConfigureAwait` discipline by returning the task directly). Update the `ConversationAccess` summary to say it is the one gate shared by the guards and the inbox, tag and quick-reply services. `CallerAccessGuard.CanSeeAsync`, `AppliesVisibility`, `HasAssign` and every constructor stay unchanged.

### D. Tests

7. `tests/architecture/Nx.Architecture.Tests/OmnichannelContactAndGateStructureTests.cs` (new; copy the private `Body`/`IsMemberStart`/`Constant` helpers from `OmnichannelRoundTripStructureTests.cs:121-150`, do not share them; structural tests only, no line-count caps):
   - `InboxQuerySql_HasNoPerSourceMoveOrLogStatements_AndNoDeadProfileStatements`: `InboxQuerySql` has no field named `MoveIdentitiesToSurvivor`, `MoveConversationsToSurvivor`, `InsertMergeLog`, `GetContact` or `ListContactConversationIds`; `MoveSourcesToSurvivor` contains `unnest(`, `organization_id = $1`, `INSERT INTO omni_contact_merge_log`, `omni_channel_identity` and `omni_conversation`.
   - `TryMergeAsync_MovesAndLogsInOneStatementForAllSources`: the `TryMergeAsync` body contains `InboxQuerySql.MoveSourcesToSurvivor` exactly once, contains no `foreach (Guid sourceRoot`, no `MoveAsync(`, no `InsertMergeLog`; the file contains no `private static async Task<List<Guid>> MoveAsync`.
   - `ReadProfileAsync_IsOneStatement`: the `ReadProfileAsync` body contains `InboxQuerySql.GetContactProfile` and none of `ResolveAsync(`, `ListContactConversationIds`, `InboxQuerySql.GetContact,`; `UpdateContactAsync` still calls `ReadProfileAsync(` and `ResolveAsync(`.
   - `CallerGate_HasOneImplementation`: across every `*.cs` under `server/Nx.Application/Omnichannel`, `GetActiveCallerAsync(` occurs only in `Tags/ConversationAccess.cs`; `CallerAccessGuard.cs` and `Routing/RoutingAccessGuard.cs` each contain `ConversationAccess.GateAsync(` and no `HasPermission(permission)`.
8. `tests/server/Nx.Application.Tests/OmnichannelCallerGateTests.cs` (new): a `[Theory]` decision table run against the three entry points (`ConversationAccess.GateAsync` is internal, so use `InternalsVisibleTo` as the other tests in this assembly do; if it is not visible, test through `CallerAccessGuard` and `RoutingAccessGuard` only): `Gate_ActiveCallerWithPermission_IsOk`, `Gate_ActiveCallerWithoutPermission_IsForbidden`, `Gate_InactiveCaller_IsUnauthorized` (member status not active, even when the permission is held), `Gate_UnknownMember_IsUnauthorized`, `Gate_EmptyMemberOrOrganization_IsUnauthorized`; each asserts the same `OpStatus` from all three entry points. Reuse `InMemoryIdentityStore` and the `Ctx(...)` request-context builder pattern of `OmnichannelServiceTests.cs:42,797-830` (copy the builder privately).
9. `InboxQueryStoreIntegrationTests.cs` (CI only; existing merge tests stay unedited): add `MergeContacts_ThreeSources_LogsOneRowPerSourceWithItsOwnIdentitiesAndConversations` — one survivor and three sources in one organization, where source 1 has an identity and a conversation, source 2 has two conversations, source 3 has one identity and no conversation; after `MergeContactsAsync(organization, s_m1, survivor, [s1, s2, s3], At(9))` assert `Status == Ok`, `MovedConversationIds` equals the union of the moved conversations, exactly one `omni_contact_merge_log` row per source (`merged_id`, `survivor_id`, `actor_member_id = s_m1`, `identity_ids` and `conversation_ids` equal to that source's own ids, never another source's), distinct log ids, and every identity and conversation of the sources now has `contact_id = survivor`; then, to prove isolation, a second call whose `sourceContactIds` holds a contact id seeded in another organization returns `OpStatus.NotFound` and moves nothing. Add `UpdateContact_ReturnsTheUpdatedProfileWithConversationIds` — update the name and phone of a contact that has two conversations and assert the returned `ContactProfile` has the new values and both conversation ids ordered by id.

## Constraints

- Follow `omnichannel`, `csharp-aot`, `testing`, `do-not-do` and `review-gates`: two-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members, no `Nx`/`Nalix` type prefixes, hand-written Npgsql with `NpgsqlDataReader` mappers only, `organization_id` in every predicate and forced row-level security, no default interface members, no `System.Security.Cryptography` in `server/`.
- Never put names, phones, provider ids, message text or PSIDs into logs, the audit detail or any `NOTIFY` payload; the merge audit entry keeps ids and counts only and no log line is added.
- The most plausible wrong fix for B is to keep the loop and only batch the three commands into one `NpgsqlBatch` per source: that still sends 10 round trips for 10 sources and keeps the per-source `Guid.CreateVersion7()` loop. The statement must take all sources at once. Another wrong fix is to drop the log row for a source that moved nothing; today every source gets a log row and an unmerge follow-up reads them.
- The most plausible wrong fix for C is deleting `RoutingAccessGuard` or `CallerAccessGuard` and changing their callers: the Host composition root (`server/Nx.Host/Composition/OmnichannelComposition.cs`) is outside this prompt and other open work owns it. Delegate the body, keep the types.
- The most plausible wrong fix for A is calling `GetContactProfile` and keeping the `ResolveAsync` call in `ReadProfileAsync`; the profile statement already resolves the chain, and both callers pass a root.
- Do not edit `ResolveContact`, `ResolveContacts`, `GetContactProfile` (their text is pinned by `SqlTenantIsolationGuardTests`, `ContactMergeChainStructureTests` and `ContactMergeChainPolicyTests`); `ContactMergeChainStructureTests.SqlCap_IsDerivedFromThePolicyConstant` counts exactly two recursive statements in `InboxQuerySql.cs`, so the new statement must not contain `WITH RECURSIVE` or a numeric `depth <`.
- Do not add tests that cap or pin a file's line count (owner decision, prompt 215). Do not add a wire packet, touch `contracts/` or the golden manifest, or add a migration.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `InboxQuerySql` has no field `GetContact`, `ListContactConversationIds`, `MoveIdentitiesToSurvivor`, `MoveConversationsToSurvivor` or `InsertMergeLog`, and has `MoveSourcesToSurvivor` containing `unnest(`, `organization_id = $1` and `INSERT INTO omni_contact_merge_log`; `OmnichannelContactAndGateStructureTests.InboxQuerySql_HasNoPerSourceMoveOrLogStatements_AndNoDeadProfileStatements` passes.
- [ ] `TryMergeAsync` contains no `foreach` over `sourceRoots` and no `MoveAsync(`, and `OmnichannelContactAndGateStructureTests.TryMergeAsync_MovesAndLogsInOneStatementForAllSources` passes; a merge of N sources issues one move-and-log statement instead of 3N (N up to 10).
- [ ] `ReadProfileAsync` runs exactly one statement (`InboxQuerySql.GetContactProfile`); `UpdateContactAsync` issues 3 statements (resolve, update, profile) instead of 5; `OmnichannelContactAndGateStructureTests.ReadProfileAsync_IsOneStatement` passes and `InboxContactReadStructureTests` and `OmnichannelRoundTripStructureTests.ContactMerge_ResolvesInOneSetBasedStatement` still pass unedited.
- [ ] `GetActiveCallerAsync(` appears in `server/Nx.Application/Omnichannel` only in `Tags/ConversationAccess.cs`; `OmnichannelContactAndGateStructureTests.CallerGate_HasOneImplementation` and every `OmnichannelCallerGateTests` case pass (inactive caller gives `OpStatus.Unauthorized`, active caller without permission gives `OpStatus.Forbidden`, active caller with permission gives `OpStatus.Ok`, from all entry points).
- [ ] CI-only: `InboxQueryStoreIntegrationTests.MergeContacts_ThreeSources_LogsOneRowPerSourceWithItsOwnIdentitiesAndConversations`, `UpdateContact_ReturnsTheUpdatedProfileWithConversationIds` and every pre-existing merge test pass, and `SqlPrepareSmokeIntegrationTests` prepares `MoveSourcesToSurvivor` (do not skip or weaken any test).
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The tag store, quick-reply store, routing engine, auto-assign store and conversation list/search SQL (already set-based; no provable defect), the Zalo account manager model, and any change to who can see or handle a conversation.
- Deleting `RoutingAccessGuard` or `CallerAccessGuard`, or touching `server/Nx.Host`, `server/Nx.Handlers`, `ui/`, identity or RBAC code (other open prompts own those areas).
- The double routing-settings read in `SendChannelMessageAsync` and the conversation re-read in `InboundMessageFanOut.PublishContactAsync` (suspected only; no measurement).
- Any schema change, wire change or new packet.
