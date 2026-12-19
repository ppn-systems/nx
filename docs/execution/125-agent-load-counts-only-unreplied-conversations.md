# 125 — Make load-based auto-distribution count only conversations still waiting for an agent's answer

> **Type:** fix
> **Scope:** `server/omnichannel-routing` — one SQL statement (`RoutingSql.GetLoads`), the load-based tie-break in `PostgresAutoAssignStore`, the in-memory mirrors in `tests/server/Nx.Server.TestDoubles`, tests, and the omnichannel skill text. No wire, contract, migration or client change.
> **Depends on:** 117 (merged: removed the `SetConversationState` control, so nobody can move a conversation out of `Open`). Parallel prompts: 122 and 124 touch `contracts/**` and `tests/contracts/**` golden manifests (this prompt touches none of them); 119 edits `.github/workflows/ci.yml` (this prompt does not).
> **Branch:** `fix/125-agent-load-counts-only-unreplied-conversations`
> **Migration:** none. Do not add or edit any file under `server/Nx.Infrastructure/Migrations/`. The data needed already exists (`omni_conversation.waiting_since`, see Findings). `server/Nx.Infrastructure/Migrations/Scripts/` holds only `0001_baseline.sql`; a future migration would be a new `0002_<slug>.sql` next to it, but this prompt needs none.
> **Contracts / wire:** none. `WireProtocol.Version` stays `1`, `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` is not edited, `AgentAvailabilityWire` is not edited (see Out of scope for what 126 does).
> **Commit read:** `origin/master` at `d316b6a`. Every `path:line` below is `git show origin/master:<path>`; the working tree is not at master, so re-verify with `git grep -n <pattern> origin/master -- <paths>` after `git fetch origin master`.
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Omnichannel/RoutingSql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresAutoAssignStore.cs`
> - `server/Nx.Domain/Omnichannel/Routing/RoutingRecords.cs`
> - `server/Nx.Abstractions/Omnichannel/RoutingResults.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IAgentAvailabilityStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryRoutingStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/server/Nx.Application.Tests/AgentLoadIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/RoutingServiceTests.cs`
> - `.agents/skills/omnichannel/SKILL.md`
> - `.agents/skills/omnichannel/reference/routing-and-inbox.md`

## Context

Prompt 117 removed the only way to move a conversation to `Pending` or `Resolved`. The `state` column and `ConversationState` enum remain, and a customer message reopens any non-`Open` conversation. The load-based policy ranks agents by "open conversations assigned to the agent". With no way to close a conversation that count only grows, so the ranking stops reflecting real work. The owner's direction: an agent's load counts only the conversations assigned to that agent whose latest message is from the customer and has not been answered yet; an answer by that agent, or by another agent, through the conversation drops it from the load. Round-robin must not change.

## Definition: "unreplied" (used everywhere in this prompt)

A conversation is **unreplied** iff `omni_conversation.waiting_since IS NOT NULL`. `waiting_since` is maintained by the single statement `UpdateConversationAfterMessage` (`OmnichannelSql.cs:268-294`): set to the first unanswered customer time on a customer message (`WHEN $5 THEN COALESCE(waiting_since, $4)`), cleared by an agent outbound message or by the account's own phone reply (`WHEN $7 THEN NULL`, where `$7` is `isOutbound` / `input.IsSelf`), and left unchanged by internal notes (both flags false). Therefore:

- A customer message makes it unreplied; further customer messages keep the original `waiting_since`.
- An outbound message by any agent, or a reply typed on the connected phone (`IsSelf`), makes it answered for every assignee (the statement is conversation-wide, not per member).
- Internal notes (`AppendInternalNoteAsync`) never answer it. Reactions never answer it: agent reactions are outbound jobs (`InsertReactionJob`, `OmnichannelSql.cs:533`) and customer reactions write `customer_reaction`; neither path calls `UpdateConversationAfterMessage`.
- `state` is NOT part of the definition. A legacy `Pending` or `Resolved` row that still has `waiting_since` set is an unanswered customer message and counts.
- An agent's load = the number of unreplied conversations whose `assignee_member_ids` contains that agent (escalation can add several assignees; each one carries the conversation until it is answered).

## Findings

- Verified: the engine has two modes. Round-robin picks with `WeightedCycle.Pick` from the persisted cycle and never reads load except for the `MaxUnrepliedPerAgent` filter (`PostgresAutoAssignStore.cs:166-179`, `:202-230`). Load-based picks the minimum by `IsBetter` (`PostgresAutoAssignStore.cs:181-200`).
- Verified (the defect): `IsBetter` ranks by `AgentLoad.OpenAssigned` first, then `last_assigned_at` (`PostgresAutoAssignStore.cs:241-244`). `OpenAssigned` is `COUNT(*) FILTER (WHERE c.state = Open)` over assigned conversations (`RoutingSql.cs:132-140`, col 1). With 117 merged this only grows, so load-based degenerates into "whoever was assigned least in total".
- Verified: `AgentLoad.Unreplied` already exists and is the right number except for the extra state filter: `COUNT(c.id) FILTER (WHERE c.state = Open AND c.waiting_since IS NOT NULL)` (`RoutingSql.cs:135`; record `RoutingRecords.cs:84`). It already feeds the cap `MaxUnrepliedPerAgent` in three places: `PostgresAutoAssignStore.cs:170` (inside the assignment transaction), `RoutingEngine.cs:380-397` (candidate pre-filter, reads `loads[i].Unreplied`), and the in-memory mirror `InMemoryRoutingStore.cs:318-325`.
- Verified: the state filter is wrong for legacy rows only. A customer message reopens a non-open conversation (`OmnichannelSql.cs:291`), but a `Resolved`/`Pending` row that predates 117 keeps its `waiting_since` until then and is currently excluded from `Unreplied` while it is genuinely unanswered.
- Verified: every other place an "open assigned count" is computed: only `GetLoads` SQL (`RoutingSql.cs:132`, reached through `RoutingSessionQueries.ReadLoadsAsync`, `RoutingSessionQueries.cs:66-98`, called by `PostgresAgentAvailabilityStore.GetLoadsAsync` `:95-107` and `PostgresAutoAssignStore.PickAsync` `:159`) and its in-memory mirror (`InMemoryRoutingStore.cs:185-197` computes `mine.Length` for Open and `WaitingSince is not null` for unreplied, `:335` orders load-based by `OpenAssigned`). `AgentAvailabilityService` forwards both numbers into `AgentAvailabilityRow` (`AgentAvailabilityService.cs:100-113`, `:166`, `:188-201`) and `OmnichannelWireMapper.cs:309-310` maps them onto `AgentAvailabilityWire.OpenAssigned` / `.Unreplied` (`contracts/Nx.Contracts.Omnichannel/Routing/AgentAvailabilityWire.cs:33,37`).
- Verified: nothing in `app/`, `ui/`, `wasm/` or `satellites/` reads `AgentAvailabilityWire`, `OpenAssigned` or the availability list (`git grep -n "AgentAvailabilityWire\|ListAgentAvailability\|OpenAssigned" origin/master -- app ui wasm satellites` returns nothing). The portal routing page only labels the mode "fewest unreplied conversations first" (`wasm/Nx.Web/Resources/Strings.en.resx:248`) and edits the cap; the label already describes the intended behavior, so no portal change is needed. The only wire consumer is the realtime event `AgentAvailabilityChangedEvent` (`0x4804`) and `ListAgentAvailabilityReply` (`0x4025`), built by the server.
- Verified: no data is missing. `omni_conversation` has `last_inbound_at`, `last_outbound_at` and `waiting_since` (`0001_baseline.sql:818-823`) and `last_inbound_at`/`last_outbound_at` are maintained by the same statement (`OmnichannelSql.cs:272,277`). There is no `last_message_direction` column and none is needed: `waiting_since IS NOT NULL` is exactly "the latest non-note message is from the customer" because the one writer sets it on customer messages and clears it on every agent/phone message. Partial indexes on `waiting_since IS NOT NULL` exist (`0001_baseline.sql:839-850`), so no new index is needed either.
- Verified: the lifecycle is already pinned in `RoutingStoreIntegrationTests.WaitingSince_SetByInbound_ClearedByReply_UntouchedByNotes_ClearedByPhoneReply` (`RoutingStoreIntegrationTests.cs:180-205`) and `PostgresOmnichannelStoreIntegrationTests.cs:217-218` (note vs reply). This prompt pins the load numbers on top of it, it does not re-pin the lifecycle.
- Verified (test double drift): `InMemoryOmnichannelStore.ApplyInboundMessageAsync` always records an inbound message and sets `WaitingSince = conversation.WaitingSince ?? input.SentAt` (`InMemoryOmnichannelStore.cs:361-380`), ignoring `IsSelf`; Postgres stores an `IsSelf` message as `Outbound`/`Sent` and clears waiting (`PostgresInboundMessageStore.cs:71-72,134-136`). The in-memory store must mirror that or a phone reply would never drop load in service-level tests.
- Verified: existing seeded load-balanced tests keep passing after the fix because their seeds all carry a `WaitingSince`: `RoutingServiceTests.SeedAssigned` defaults to `_time.GetUtcNow()` (`RoutingServiceTests.cs:593-594`), `RoutingSweepCharacterizationTests.SeedConversation` sets `waiting` (`:519`). `RoutingServiceTests.LoadBalanced_PicksTheAgentWithTheLowestOpenLoad` (`:203-214`) and `RoutingSweepCharacterizationTests.LoadBalanced_SeededLoads_DrainOfFour_UsesLoadThenLastAssignedThenOrder` (`:118-133`) are therefore the characterization of the unchanged ordering.
- Suspected: `AgentLoad.OpenAssigned` stays computed but becomes informational only. Confirm with `git grep -n "OpenAssigned" origin/master -- server` that after this prompt only `AgentAvailabilityService`/mapper forward it and no routing decision reads it.
- Suspected (do not fix here): an outbound message clears `waiting_since` when it is appended, before delivery; a message whose delivery later fails (`DeliveryState.Failed`) still counts as an answer. Note it in the PR body only.

## Tasks

Work in two commits so the first one proves the tests describe today's behavior. Commit 1 must be green on unchanged production code.

### Commit 1 — characterization tests (no production change)

1. Create `tests/server/Nx.Application.Tests/AgentLoadIntegrationTests.cs` (`[Trait("Category", "Integration")]`, `IAsyncLifetime`, same harness as `RoutingStoreIntegrationTests.cs:21-64`: `PostgresTestDatabase`, `SqlMigrationRunner.MigrateAsync`, an `nx_runtime` NOBYPASSRLS user, `PostgresOmnichannelTestStores`, `PostgresAgentAvailabilityStore`, `PostgresAutoAssignStore`). Use fixed times only (`At(minutes)` from a constant `DateTimeOffset`, as in `RoutingStoreIntegrationTests.cs:340`). Add characterization facts that pass on the current code:
   - `GetLoads_CountsOpenAssignedAndUnreplied_ForAgentsWithAndWithoutConversations`: agent `a` assigned two `Open` conversations (one unanswered, one answered by a reply), agent `b` with none (row still returned, `0/0`). Assert `AgentLoad(a, 2, 1)` and `AgentLoad(b, 0, 0)`.
   - `GetLoads_NoteAndReaction_DoNotAnswer`: after an inbound message, `AppendInternalNoteAsync` and `EnqueueReactionAsync` (or `SetReactionAsync`, whichever the existing `OmnichannelMessageActionStoreIntegrationTests.cs` uses) leave `Unreplied == 1`; `AppendOutboundMessageAsync` then makes it `0`.
   - `GetLoads_PhoneReply_DropsTheUnrepliedCount`: an `IsSelf = true` message after the customer message makes `Unreplied == 0`.
   - `GetLoads_AnswerByAnotherAgent_DropsTheCountForEveryAssignee`: conversation assigned to `[a, b]` (use `SetConversationAssigneesAsync`), reply appended with a third member id as sender, both `a` and `b` read `Unreplied == 0`.
   - `LoadBalancedPick_TodayRanksByOpenAssigned`: agents `a` (two answered `Open` conversations) and `b` (one unanswered), `Mode = RoutingMode.LoadBalanced`; assert the pick is `b` (fewer open). This single test is the one that flips in commit 2; name it so the diff shows the flip.
   - `RoundRobinPick_IgnoresLoad`: same data with `RoutingMode.RoundRobin` and `MaxUnrepliedPerAgent = 0`; assert the pick follows the persisted weighted cycle (first candidate in pool order) and not the load. This stays unchanged in commit 2.
   - `GetLoads_IsolatedByOrganization`: the same member id queried from org B returns `0/0` for org A's conversations.
2. In `tests/server/Nx.Application.Tests/RoutingServiceTests.cs`, keep `LoadBalanced_PicksTheAgentWithTheLowestOpenLoad` as is (it is already the in-memory characterization). Add `RoundRobin_IgnoresAnswerState_ForOrdering` using `SeedAssigned` with different `WaitingSince` states and asserting plain weighted order `[a1, a2, a3]` is unchanged. Do not change `SeedAssigned` in this commit.

Run the Verification block. Commit 1 message: `test(omnichannel): characterize agent load counts and load-balanced ranking [exec/125]`.

### Commit 2 — fix

3. `server/Nx.Infrastructure/Persistence/Omnichannel/RoutingSql.cs` — change only `GetLoads` (`:132-140`): keep the column list and order `(member_id, open, unreplied)` so `RoutingSessionQueries.ReadLoadsAsync` (`:93`) is untouched. Third column becomes `(COUNT(c.id) FILTER (WHERE c.waiting_since IS NOT NULL))::int`, i.e. drop the `c.state = {ConversationStateOpen}` term. Leave the first column (`OpenAssigned`) exactly as is. Statement stays a `const`, single statement, `$1` organization / `$2::uuid[]`, `organization_id` in the join, no new literal enum (the remaining `{ConversationStateOpen}` still comes from `SqlEnumValues`). Keep a one-line comment above it stating the definition of unreplied from this prompt.
4. `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresAutoAssignStore.cs` — in `IsBetter` (`:233-254`) compare `Unreplied` instead of `OpenAssigned` (`candidateLoad.Unreplied != currentLoad.Unreplied` then `<`). Keep the `last_assigned_at` tie-break and the pool-order final tie unchanged. Do not touch `PickAsync`'s round-robin branch (`:202-230`) or the cap filter (`:166-174`). File must stay at or below 500 lines (it is 255).
5. Doc comments only (no signature change): `RoutingRecords.cs:80-84` (`OpenAssigned`: "open conversations assigned to the member; informational, not used by routing"; `Unreplied`: "conversations assigned to the member whose latest customer message has not been answered (`waiting_since` set)"), `RoutingResults.cs:22-24` (same wording), `IAgentAvailabilityStore.cs:34` (`Counts assigned and unreplied conversations for the given members`). Do not rename `OpenAssigned`; renaming or removing it is the wire cleanup in 126.
6. `tests/server/Nx.Server.TestDoubles/InMemoryRoutingStore.cs`: in `GetLoadsAsync` (`:185-197`) compute `Unreplied` as `conversations.Count(c => c.AssigneeMemberIds.Contains(id) && c.WaitingSince is not null)` (no state test), keep `OpenAssigned` as the `State == Open` count; in `Pick` (`:332-338`) order by `.Unreplied` instead of `.OpenAssigned`. Mirrors steps 3 and 4 exactly.
7. `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`: in `ApplyInboundMessageAsync` (`:361-380`) when `input.IsSelf` record `Direction = MessageDirection.Outbound`, `DeliveryState = DeliveryState.Sent`, leave `LastInboundAt` unchanged and set `WaitingSince = null`; otherwise unchanged. Run the full `Nx.Application.Tests` and `Nx.Host.Tests` suites after this edit: any in-memory test that relied on the old `IsSelf` behavior is a test bug to fix in place only if it is inside Declared paths, otherwise a blocker issue.
8. Flip the one commit-1 test in `AgentLoadIntegrationTests.cs`: rename `LoadBalancedPick_TodayRanksByOpenAssigned` to `LoadBalancedPick_RanksByUnrepliedNotOpenCount` and assert the pick is `a` (zero unreplied) over `b` (one unreplied). Add:
   - `GetLoads_LegacyResolvedAndPendingRowsWithWaitingSince_CountAsUnreplied`: set `state` to `Resolved` and `Pending` by raw admin SQL (as `RoutingStoreIntegrationTests.cs:217,241` do) on two unanswered assigned conversations; `Unreplied == 2`, `OpenAssigned == 0`.
   - `GetLoads_AnsweredOpenConversations_NeverAccumulate`: one agent, ten conversations each customer-message then agent-reply; `Unreplied == 0` while `OpenAssigned == 10`. This is the regression test for the reported symptom.
   - `LoadBalancedPick_AfterTheAgentAnswers_TheyBecomeTheLeastLoadedAgain`: `a` has one unanswered, `b` has none; pick is `b`; append a reply on `a`'s conversation; the next queued conversation routes to `a` (zero unreplied vs the newly assigned `b`); assert both picks.
   - `MaxUnrepliedCap_UsesTheSameCount_AndAnsweringFreesTheAgent`: `MaxUnrepliedPerAgent = 1`, agent `a` with one unanswered conversation is not eligible (`AssignedMemberId` null); after a reply on it `a` is eligible.
9. In `RoutingServiceTests.cs` change the private `Seed`/`SeedAssigned` helpers (`:593-615`) to accept `DateTimeOffset? waitingSince` where `null` means answered (do not default `null` to "now" for the new `SeedAnswered(MemberId)` helper; keep `SeedAssigned(member, waitingSince = null)` defaulting to now so existing call sites are unchanged). Add:
   - `LoadBalanced_IgnoresAnsweredConversations`: `a1` has three answered `Open` conversations, `a2` has one unanswered, `a3` none. The first queued conversation routes to `a3`; the second routes to `a1` (zero unreplied, never assigned) and not to `a2`.
   - `LoadBalanced_AgentLoadDropsWhenAnswered`: seed `a1` one unanswered, `a2` none; route -> `a2`; answer `a1`'s conversation through the in-memory store's outbound append (the method that sets `WaitingSince = null`, `InMemoryOmnichannelStore.cs:982`); route again -> `a1`.
   - `ListAvailability_ReportsUnrepliedWithoutAnsweredConversations`: `ListAvailabilityAsync` row for an agent with one answered and one unanswered `Open` conversation has `Unreplied == 1` and `OpenAssigned == 2`.
10. Docs: `.agents/skills/omnichannel/reference/routing-and-inbox.md` — (a) in the states table (`:11-16`) set "Counts toward agent load" to "Only while `waiting_since` is set (customer message not yet answered); the state itself no longer matters", (b) mode `LoadBalanced` (`:26`): "lowest unreplied load (conversations assigned to the agent whose latest customer message is unanswered), tie → oldest `last_assigned_at`", (c) max-unreplied cap (`:30`): drop "open conversations with" and say "counted from conversations with `waiting_since` set, regardless of `state`". `.agents/skills/omnichannel/SKILL.md:40` and `:69` ("counting `pending`/`snoozed` toward load") — reword to the same definition. Change nothing else in these files.

Run the Verification block. Commit 2 message: `fix(omnichannel): load-balanced routing counts only unreplied conversations [exec/125]`.

## Constraints

- Skills: `omnichannel`, `identity-and-deployment` (tenancy), `csharp-aot`, `testing`, `review-gates`, `do-not-do`.
- SQL guard rails: `RoutingSql.GetLoads` stays a `const` single statement with typed parameters (`$1` organization, `$2::uuid[]`) and `organization_id` in the statement (`SqlTenantIsolationGuardTests` fails otherwise and the statement must not be added to its global allowlist); enum values only through `SqlEnumValues` (`SqlEnumLiteralLintTests` fails on a bare integer next to `state`, `direction` etc.); the statement is also sent by `SqlPrepareSmokeIntegrationTests` (PREPARE + EXPLAIN), so it must still prepare against the migrated schema with the same parameter types (no `SqlSmokeCatalog.ExplicitParameterTypes` change needed because parameters are unchanged). No new SQL constant is added.
- Architecture caps that apply, quoted; never raise one: `OmnichannelPersistenceStructureTests` fixes `IAgentAvailabilityStore` at 4 methods (`("IAgentAvailabilityStore", "PostgresAgentAvailabilityStore", 4)`), the total persistence port methods at `Assert.Equal(15, total)`, any omnichannel port at `if (methods > 8)`, port files at `if (lines > 200)`, Infrastructure omnichannel files at `if (lines > 900)` and `Postgres*Store.cs` at `lines > 500`; `OmnichannelApplicationStructureTests` fixes `RoutingCollaboratorInterfaces_StaySegregated` at `int[] expected = [3, 2, 1, 3]` and `RoutingService.cs` at `lines <= 150`; Application omnichannel files at `int limit = collaborators.Contains(relative) ? 450 : 800;`. This prompt adds no port method, no interface member and no Application file.
- In-memory doubles in `tests/server/Nx.Server.TestDoubles/**` must mirror Postgres exactly (steps 6 and 7); a double that disagrees with `RoutingSql.GetLoads` is a defect.
- Tests are deterministic: fixed `DateTimeOffset` constants and `FakeTimeProvider`, no `DateTime.UtcNow`, no sleeps, no ordering that depends on `Guid.CreateVersion7()` time ordering (give explicit pool order via `RoutingAgent(memberId, weight, sortOrder)`).
- Integration tests use `PostgresTestDatabase` and `[Trait("Category", "Integration")]`; they need Docker and, per `PostgresTestDatabase.StartAsync`, throw when no server is reachable instead of skipping. Do not add a skip guard.
- C# rules: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members, `.ConfigureAwait(true)` in tests as in neighbouring files, no `Nx`/`Nalix`/`Avalonia` type prefixes, no `System.Security.Cryptography` in `server/`.
- Plausible wrong fixes, do not do them: (1) adding a `last_message_direction` column or any migration — `waiting_since` already encodes it and a second source of truth would drift; (2) changing `UpdateConversationAfterMessage` — its behavior is the specified lifecycle and is already tested; (3) deleting `OpenAssigned` from `AgentLoad`/`AgentAvailabilityRow`/`AgentAvailabilityWire` here — that is a wire change reserved for 126 and would collide with 122/124 on golden manifests; (4) making round-robin load-aware or changing the weighted cycle; (5) counting unreplied per member by `last_read_seq` — read state is not an answer; (6) treating notes or reactions as answers.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `RoutingSql.GetLoads` third column is `(COUNT(c.id) FILTER (WHERE c.waiting_since IS NOT NULL))::int` with no `state` term; first column unchanged; `git grep -n "GetLoads" -- server` shows no other load SQL.
- [ ] `PostgresAutoAssignStore.IsBetter` compares `Unreplied` first and `last_assigned_at` second; the round-robin branch and the cap filter are byte-for-byte unchanged (`git diff` shows no hunk in `PickAsync` lines `166-230`).
- [ ] `AgentLoadIntegrationTests.GetLoads_AnsweredOpenConversations_NeverAccumulate` passes: ten answered `Open` conversations give `AgentLoad(a, 10, 0)`.
- [ ] `AgentLoadIntegrationTests.LoadBalancedPick_RanksByUnrepliedNotOpenCount` passes: agent with zero unreplied but two open conversations is picked over the agent with one unreplied conversation.
- [ ] `AgentLoadIntegrationTests.GetLoads_NoteAndReaction_DoNotAnswer` and `GetLoads_PhoneReply_DropsTheUnrepliedCount` and `GetLoads_AnswerByAnotherAgent_DropsTheCountForEveryAssignee` pass with the exact values stated in the tasks.
- [ ] `AgentLoadIntegrationTests.GetLoads_LegacyResolvedAndPendingRowsWithWaitingSince_CountAsUnreplied` passes (`Unreplied == 2`, `OpenAssigned == 0`).
- [ ] `AgentLoadIntegrationTests.RoundRobinPick_IgnoresLoad` is byte-identical between commit 1 and commit 2 and passes in both.
- [ ] `AgentLoadIntegrationTests.GetLoads_IsolatedByOrganization` passes: org B reads `AgentLoad(member, 0, 0)` for org A's assignee.
- [ ] `RoutingServiceTests.LoadBalanced_IgnoresAnsweredConversations`, `LoadBalanced_AgentLoadDropsWhenAnswered`, `ListAvailability_ReportsUnrepliedWithoutAnsweredConversations` pass; `RoutingServiceTests.LoadBalanced_PicksTheAgentWithTheLowestOpenLoad` and `RoutingSweepCharacterizationTests.LoadBalanced_SeededLoads_DrainOfFour_UsesLoadThenLastAssignedThenOrder` pass without edits.
- [ ] `SqlTenantIsolationGuardTests`, `SqlEnumLiteralLintTests` and `SqlPrepareSmokeIntegrationTests.AllHandWrittenSqlStatements_PrepareAndPlan_AgainstTheMigratedSchema` pass unchanged.
- [ ] No file under `contracts/`, `tests/contracts/`, `server/Nx.Infrastructure/Migrations/`, `app/`, `wasm/`, `ui/`, `satellites/`, `.github/` is in the diff (`git diff --stat origin/master...HEAD`).
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet build tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

The `Nx.Application.Tests` run includes the Docker-gated `Category=Integration` classes (`AgentLoadIntegrationTests`, `RoutingStoreIntegrationTests`, `SqlPrepareSmokeIntegrationTests`); Docker must be running. If Docker is unavailable, stop and open a blocker issue instead of reporting the SQL as verified.

## Out of scope

- Any wire or contract change. `AgentAvailabilityWire.OpenAssigned` (`SerializeOrder(3)`) and `.Unreplied` (`SerializeOrder(4)`), `AgentAvailabilityRow`, `AgentLoad` keep their shape. The later Omnichannel wire-cleanup prompt (126) should: remove `OpenAssigned` from `AgentAvailabilityWire`, `AgentAvailabilityRow`, `AgentLoad`, `OmnichannelWireMapper.cs:309`, the first column of `RoutingSql.GetLoads`, and the in-memory mirror; keep `Unreplied` (optionally rename to `UnrepliedCount`); update `wire-manifest.v1.txt` lines for `0x4025` and `0x4804` and the golden files in the same PR with `WireProtocol.Version` still `1`; and decide with the owner whether `ConversationWire.State`, `ConversationQueryWire.States` and the `state` column can go (117 left them). Sequence 126 after 122 and 124 merge.
- Removing the `state` column, `ConversationState`, or the `state = Open` guards in routing (`RoutingEngine.cs:138,206`, `RoutingSql` queue queries) — those decide which conversations can be routed, not agent load.
- Changing when `waiting_since` is cleared (for example waiting for delivery confirmation so failed sends still count as unanswered), reactions, notes, or `UpdateConversationAfterMessage`.
- Any client work: no app or portal screen reads the load numbers (verified above), so there is nothing to change in `app/`, `ui/` or `wasm/`.
- A per-agent "load" display, a new index, or a new migration.
