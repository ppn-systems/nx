# 779 — Choosing an agent reads only waiting conversations

> **Type:** perf
> **Scope:** server omnichannel
> **Depends on:** none. 778, 780, 781, 782, 783, 784 run beside this one and share no file with it; 751, 762, 764, 765, 772, 774 and 777 are in flight
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Omnichannel/RoutingSql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresAutoAssignStore.cs`
> - `tests/server/Nx.Application.Tests/AgentLoadIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/RoutingStoreIntegrationTests.cs`
> - a new test class beside the named ones, if a new test fits none of them

Read the `postgres-and-tenancy`, `omnichannel`, `csharp-conventions` and `testing` skills first.

Part of the refactoring and performance work the owner asked for on 2026-12-31. The numbers were measured on a throwaway PostgreSQL 16 with 100,000 conversations and 930,000 chat messages, or counted in the code; check them before you build on them.

## Findings (read at `d49a80e6`)

- **Where:** server/Nx.Infrastructure/Persistence/Omnichannel/RoutingSql.cs:140-148 (GetLoads); callers RoutingSessionQueries.cs:83, PostgresAutoAssignStore.PickAsync, PostgresAgentAvailabilityStore.cs:123, server/Nx.Application/Omnichannel/Routing/RoutingEngine.cs:270, AgentAvailabilityService.cs:106 and :182
- **What:** GetLoads left-joins omni_conversation on `assignee_member_ids @> ARRAY[m.member_id]`. `waiting_since IS NOT NULL` stands only in the FILTER, so all conversations ever held are read once per agent. The GIN index on assignees cannot help, because `@>` is not leakproof under forced row security. Measured with 100,000 conversations: 10 agents 350-390 ms (1M array comparisons, temp files), 40 agents about 1.0 s. With `waiting_since IS NOT NULL` and the kind as row conditions, on the existing ix_omni_conversation_waiting_keyset: 20 ms with one subquery per agent, 2 ms with assignees unnested and joined (2,000 waiting).
- **Checked by a second reader:** Rewrite GetLoads as proposed (waiting direct conversations first, unnest the assignees, left-join to the asked members); about -5/+8 lines, no migration. Two additions. (1) PickAsync also reads the loads for round-robin without a cap, where FilterUnderUnrepliedCap returns its input and ignores them; skipping the read there is about 2 lines and takes the query out of the locked section for that setting. It also helps ConversationClaim (an agent's first reply to an unassigned conversation), a caller the finding missed. (2) Stopping a drain pass at a full pool changes a pinned test: RoutingSweepSnapshotTests.Drain_CapTwo_ThreeAgents_TwentyQueued expects exactly 20 load reads. The stop must not apply where a conversation can still go to its sticky agent, who is chosen without the cap. Once the query costs a few ms, this step is optional. The section Change below decides where the two differ.

## Goal

choosing an agent for a new customer message reads only waiting conversations, not all history.

## Change

- Rewrite `GetLoads`: waiting direct conversations first, unnest their assignees, group, then left-join the asked members.
- `PickAsync` skips the load read for round-robin without a cap, because the result is not used there.

**Leave out.** stopping a sweep pass when all agents are full. It would change a pinned test, and it stops mattering once the query is cheap.

## Definition of done

- [ ] Measured before and after, in the PR: `EXPLAIN (ANALYZE, BUFFERS)` with 10 and 40 agents. Now 350-390 ms and about 1.0 s; after, 2-20 ms (measured).
- [ ] These tests pass unchanged: all existing cases of AgentLoadIntegration, RoutingStoreIntegration, RoutingService and RoutingSweepSnapshot.
- [ ] New tests, each of which fails without the change: two assignees both count; an agent with none gives 0; groups excluded; a duplicate id does not double a count; organization B is never counted.
- [ ] No test asserts milliseconds. Few and short tests: no case that another test already proves, no test of a constant or of its own set-up
- [ ] No migration, no change of a packet, a permission, a retention period or an owner decision. If one is needed, open a `blocked` issue
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests`, and `tests/architecture/Nx.Architecture.Tests`. A script that fills a database for the measurement stays outside the repository; its SQL goes into the PR. PostgreSQL 18 is what the servers run; say which version you measured on.

## Out of scope

- Other findings you meet on the way: name them in the PR in one line each.
