# 15 — Omnichannel auto-distribution: routing settings, agent availability, self-claim, weighted round-robin, load-based, visibility, escalation

> **Type:** feat
> **Scope:** `server/omnichannel` routing (shared: SQL migrations, host composition, realtime publisher)
> **Depends on:** 12, 14
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/0005_omnichannel_routing.sql`
> - `server/Nx.Abstractions/Persistence/IOmniRoutingStore.cs`
> - `server/Nx.Abstractions/Persistence/IOmnichannelStore.cs`
> - `server/Nx.Abstractions/Omnichannel/**`
> - `server/Nx.Domain/Omnichannel/Routing/**`
> - `server/Nx.Infrastructure/Persistence/OmniRoutingSql.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmniRoutingStore.cs`
> - `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore*.cs`
> - `server/Nx.Application/Omnichannel/**`
> - `server/Nx.Handlers/Omnichannel/OmnichannelRoutingHandlers.cs`
> - `server/Nx.Handlers/Omnichannel/ConnectionRegistryOmniPresence.cs`
> - `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
> - `server/Nx.Handlers/Realtime/RealtimePublisher.cs`
> - `server/Nx.Abstractions/Realtime/IRealtimePublisher.cs`
> - `server/Nx.Host/Startup.cs`
> - `server/Nx.Host/Program.cs`
> - `server/Nx.Host/Omnichannel/**`
> - `tests/server/Nx.Application.Tests/OmniRouting*Tests.cs`
> - `tests/server/Nx.Application.Tests/Omnichannel*Tests.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelRoutingWebSocketIntegrationTests.cs`
> - `tests/server/Nx.Server.TestDoubles/**`
> - `.agents/skills/omnichannel/reference/routing-and-inbox.md`
> - `docs/execution/15-omnichannel-routing-and-availability.md`

## Context

After prompt 12, assignees are set only by hand (`SetOmniConversationAssignees`), and every member holding `omnichannel.conversation.read` sees every conversation. Pancake's "Chế độ xoay vòng" (docs.pancake.biz/pancake/st-f7/st-p5) is the reference that sales teams in Vietnam expect. Its features:

- off with restricted visibility, or self-claim with "auto-assign to whoever replies first";
- automatic distribution to selected agents with per-agent ratios, shuffled at the start of each cycle;
- receive status Available / Away / Lock (Lock is admin-only);
- online-only or prefer-online;
- a maximum number of unanswered conversations per agent, while returning customers stay with their agent;
- working hours with an off-hours policy;
- escalation that adds another agent after X minutes unread;
- an option to apply new ratios now or after the current cycle.

This prompt implements that on the server using the contracts from prompt 14 (`0x4020–0x402A`, events `0x4804`/`0x4808`). Teams/groups with split ratios and shift schedules are out of scope.

## Findings

- Verified: the routing design in the skill (eligibility, a single SQL statement under `pg_advisory_xact_lock(inbox key)`, `IRoutingStrategy` seam, queue = oldest waiting first, idempotent assign, optimistic concurrency) — `.agents/skills/omnichannel/reference/routing-and-inbox.md` "Assignment".
- Verified: the inbox is one channel account in v1, so all settings are keyed by `channel_account_id` — same file, "Inbox model".
- Verified: online presence = at least one live authenticated connection, `ConnectionRegistry.FindConnectionsByMember` — `server/Nx.Handlers/Session/ConnectionRegistry.cs:151-190`. `Nx.Application` cannot reference `Nx.Handlers`, hence the `IOmniPresence` seam implemented in Handlers.
- Verified: permissions available — `omnichannel.conversation.read/handle/assign`, `omnichannel.channel_account.manage` — `server/Nx.Domain/Identity/Permissions.cs:89-105`.
- Verified: prompt 12 introduced `OmnichannelService`, `OmnichannelHandlers`, the `omni:<org>` realtime group, `OmnichannelInboundWorker` (publishes only when the inbound insert `Created`) — `docs/execution/12-host-omnichannel-pipeline-and-handlers.md`. Read the merged code first; names below follow it.
- Verified: `omni_conversation.assignee_member_ids uuid[]`, `last_inbound_at` exist; there is no `waiting_since` or `last_outbound_at` — `server/Nx.Infrastructure/Migrations/Scripts/0002_omnichannel.sql`.
- Suspected: prompt 12 lists conversations for any reader regardless of assignment. Visibility must be enforced in the store queries (list/sync/query/get) and in reply/note/state checks, not only in the client.

## Tasks

1. **Migration `0005_omnichannel_routing.sql`** (forced RLS on every table, `organization_id` first in every PK and index; values as in prompt 14's enums):
   - `omni_routing_settings(organization_id, channel_account_id PK part, mode smallint DEFAULT 1, online_policy smallint DEFAULT 3, visibility smallint DEFAULT 1, shuffle_each_cycle bool DEFAULT false, auto_assign_first_replier bool DEFAULT true, max_unreplied_per_agent int DEFAULT 0, keep_returning_customer_agent bool DEFAULT true, escalate_unread_after_minutes int DEFAULT 0, escalation_max_extra_agents int DEFAULT 1, use_working_hours bool DEFAULT false, utc_offset_minutes smallint DEFAULT 420, working_days jsonb NOT NULL DEFAULT '[]', off_hours_policy smallint DEFAULT 3, version int NOT NULL DEFAULT 1, updated_at, updated_by)`. A missing row means defaults.
   - `omni_routing_agent(organization_id, channel_account_id, member_id, weight int CHECK 1..100, sort_order int, last_assigned_at timestamptz NULL, PK(org, account, member))`.
   - `omni_routing_cycle(organization_id, channel_account_id, member_id, position int, remaining int, PK(org, account, member))`. This is the persisted weighted queue; a refill happens when no eligible member has `remaining > 0`.
   - `omni_agent_status(organization_id, member_id, availability smallint NOT NULL DEFAULT 1, updated_at, updated_by, PK(org, member))`.
   - `ALTER TABLE omni_conversation ADD COLUMN waiting_since timestamptz NULL, ADD COLUMN last_outbound_at timestamptz NULL, ADD COLUMN previous_assignee_member_ids uuid[] NOT NULL DEFAULT '{}', ADD COLUMN escalation_count smallint NOT NULL DEFAULT 0`. Backfill `waiting_since` = `last_inbound_at` where the last message is inbound.
   - Indexes: `(organization_id, channel_account_id, waiting_since) WHERE waiting_since IS NOT NULL` and a GIN index on `assignee_member_ids`.
   - Update `PostgresOmnichannelStore` inbound / outbound appends so the following hold:
     - inbound sets `waiting_since = COALESCE(waiting_since, sent_at)`;
     - an outbound message or a quoted reply by an agent sets `waiting_since = NULL` and `last_outbound_at`;
     - `is_self` inbound (sent from the phone) also clears waiting;
     - notes never change them.
2. **Domain** `server/Nx.Domain/Omnichannel/Routing/`:
   - records `RoutingSettings`, `RoutingAgent`, `AgentStatus`, `WorkingDay`;
   - pure `WorkingHoursCalculator.IsWithin(DateTimeOffset utcNow, short offsetMinutes, IReadOnlyList<WorkingDay>)`, supporting overnight ranges where end < start;
   - pure `WeightedCycle` helper: refill = one slot per weight unit, ordered by `sort_order`, or shuffled with `Random.Shared` when `ShuffleEachCycle`.
3. **Store** `IOmniRoutingStore` + `PostgresOmniRoutingStore` (+ `OmniRoutingSql.cs`), hand-written Npgsql, org-scoped:
   - get/upsert settings with an optimistic `version`; replace the agent list; reset the cycle;
   - get/set agent status;
   - per-agent counters: open assigned, and unreplied = assigned with `waiting_since IS NOT NULL`;
   - `TryAutoAssignAsync(org, conversationId, candidatesInOrder, policy, ct)`. One transaction under `pg_advisory_xact_lock(hashtextextended('omni-route:' || account_id, 0))`. It re-checks the conversation is still unassigned and `open`, applies the strategy in SQL/C# inside the transaction, updates `assignee_member_ids`, `previous_assignee_member_ids`, `last_assigned_at` and `remaining`, and returns the chosen member or none.
   - `ListQueuedConversationsAsync(org, account, limit)` returns unassigned, open conversations oldest `waiting_since` first. `ListEscalationCandidatesAsync(org, now)` returns open conversations whose assignees have not read past the last inbound seq for more than N minutes.
   - Add visibility predicates to the prompt 12 list/sync queries: `(@seeAll OR assignee_member_ids @> ARRAY[@me] OR (@includeUnassigned AND cardinality(assignee_member_ids) = 0))`.
4. **Application** `server/Nx.Application/Omnichannel/Routing/OmniRoutingService.cs` (+ interface in Abstractions, + `IOmniPresence { bool IsOnline(OrganizationId, MemberId) }`).

   **Settings and status packets:**
   - `Get/SetOmniRoutingSettings` and `ResetOmniRoutingCycle` require `omnichannel.channel_account.manage`.
   - Validation: agents must be active org members; weight 1–100; ≤ 200 agents; working days 0–6 with minutes 0–1440; `utc_offset_minutes` −720..840.
   - `ApplyNewWeightsNow` resets the cycle. Publish `OmniRoutingSettingsChangedEvent` to `omni:<org>`.
   - `SetOmniAgentAvailability`:
     - self may switch Available ↔ Away unless Locked;
     - setting another member, or Locked, requires `channel_account.manage`;
     - publish `OmniAgentAvailabilityChangedEvent`.
   - `ListOmniAgentAvailability` requires `conversation.read`. Online comes from `IOmniPresence`.
   - `TakeOmniConversation` requires `conversation.handle`. The conversation must be unassigned, or the caller must have `assign`. Idempotent when already assigned to the caller.

   **Eligibility** (all must hold):
   - in the account's agent list;
   - availability `Available`;
   - unreplied count < `max_unreplied_per_agent` when that is > 0;
   - online, per the online policy:
     - `OnlineOnly`: online is required;
     - `PreferOnline`: online candidates first, offline ones only when no online candidate is eligible;
     - `IgnoreOnline`: online status is not considered.
   - Off hours (when `use_working_hours` and not within hours), by `off_hours_policy`:
     - `Queue`: no automatic assignment;
     - `OnlineOnly`: force online-only;
     - `AssignAnyway`: unchanged.

   **Strategy:**
   - `RoundRobin`: weighted cycle.
   - `LoadBalanced`: lowest open-assigned load, tie → oldest `last_assigned_at`.
   - `Manual` / `SelfClaim`: no automatic pick.
   - `KeepReturningCustomerAgent`: when a resolved/pending conversation reopens and a previous assignee is in the list and not `Locked`, reassign them, ignoring the max-unreplied cap (Pancake behaviour).

   **Triggers:**
   - Called from `OmnichannelInboundWorker` **only when** the inbound insert `Created` and the conversation is unassigned (new or reopened).
   - In `SelfClaim` with `AutoAssignFirstReplier`, the first agent reply to an unassigned conversation assigns its sender (inside the reply use case).

   **Visibility:** `OmnichannelService` list/sync/get, reply, note and state apply `visibility` from the account settings for callers without `conversation.assign`:
   - `All`: everything;
   - `AssignedAndUnassigned`: mine + unassigned;
   - `AssignedOnly`: mine only.
   - Members with `assign` see all.
   - Realtime: per-message events still go to `omni:<org>`. Document that clients must filter by visibility, and make `RealtimePublisher` filter per connection by visibility when cheap: the conversation's assignees are known at publish time. **Prefer per-connection filtering**, to avoid leaking previews to agents who must not see them.
5. **Host worker** `server/Nx.Host/Omnichannel/OmnichannelRoutingWorker.cs`, every 15 s per org from `ListOrganizationIdsAsync`:
   - drain queued conversations (an agent may have come online or become Available);
   - escalation: when `escalate_unread_after_minutes > 0` and `escalation_count < escalation_max_extra_agents`, add the next eligible agent as an extra assignee and increment `escalation_count`.
   - Publish `OmniConversationChangedEvent` after commit for each change. Skipped without Postgres; cancellation-safe.
6. **Handlers** `OmnichannelRoutingHandlers.cs`: one handler per prompt 14 routing opcode. Use the same attribute set as prompt 12's handlers, with `[RequirePermission]` per Task 4. Register in `Startup.cs`; map wires in `OmnichannelWireMapper`. Implement `ConnectionRegistryOmniPresence` and register it in `Program.cs`.
7. **Tests:**
   - Unit:
     - `OmniRoutingServiceTests` with fakes: permission matrix; self can't unlock; Away/Locked are skipped; `OnlineOnly` with nobody online → stays queued;
     - `PreferOnline` falls back to offline; weights 3-2-1 give 3/2/1 over 6 picks; reset applies new weights immediately; without reset, the old cycle finishes first;
     - load-based picks the lowest load; the max-unreplied cap is skipped but a returning customer is still kept;
     - off-hours `Queue` makes no assignment;
     - first replier is auto-assigned in `SelfClaim`;
     - visibility modes on list/sync/reply.
     - `WorkingHoursCalculator` cases include an overnight shift and the UTC+7 day boundary.
   - Integration, Testcontainers (`OmniRoutingStoreIntegrationTests`):
     - two concurrent `TryAutoAssignAsync` on the same conversation → exactly one assignee;
     - 50 concurrent new conversations with weights 1-1 → 25/25;
     - `waiting_since` is set by inbound, cleared by an outbound reply, untouched by notes;
     - org B can't read org A routing rows;
     - migration `0005` applies twice idempotently.
   - `OmnichannelRoutingWebSocketIntegrationTests`: with round-robin on, an inbound message is assigned and the assignee's connection receives `OmniConversationChangedEvent`; in `AssignedOnly`, a non-assignee agent's `SyncOmniConversations` does not list it.
   - Update `BaselineSchemaMigrationTests` and `SqlTenantIsolationGuardTests`.
8. **Skill** `.agents/skills/omnichannel/reference/routing-and-inbox.md`: replace the "Assignment" algorithm table and eligibility with what is implemented (modes, availability, online policy, cycle, max unreplied, sticky returning customer, working hours, escalation, visibility). Cite Pancake as the UX reference in one line.

## Constraints

- `AGENTS.md`:
  - strict per-org isolation, fail-closed;
  - Native AOT, warnings as errors;
  - no `System.Security.Cryptography` in `server/`, so use `Random.Shared` for shuffling, which is not security-sensitive.
- `chat-domain` / `omnichannel`:
  - commit, then fan out;
  - effects only when inbound `Created`;
  - assignment idempotent;
  - concurrency is safe via the advisory lock on one node.
- Privacy: logs carry ids and counts only. Previews must not reach agents outside visibility when per-connection filtering is implemented.
- Plausible wrong fixes:
  - Round-robin state kept in memory. It must survive restarts (`omni_routing_cycle`).
  - Escalation re-assigning instead of adding. Pancake adds a primary agent, and the original assignee keeps the conversation.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] All 6 routing request opcodes from prompt 14 have handlers with `[RequirePermission]` and allow/deny tests.
- [ ] Concurrent auto-assign of one conversation yields exactly one assignee (integration test).
- [ ] Weighted cycle distribution and reset behaviour covered by tests.
- [ ] Visibility modes enforced server-side (unit + WebSocket test).
- [ ] `dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64` succeeds with 0 warnings; `Nx.Architecture.Tests` passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
```

## Out of scope

- Teams/groups with split ratios, shift schedules, skills-based routing.
- Staff statistics (response time), supervisor alert notifications.
- Client UI. Tags, quick replies and inbox query are prompts 16–17.
