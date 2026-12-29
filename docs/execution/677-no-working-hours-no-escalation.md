# 677 — Customer routing without working hours and escalation

- **Type:** refactor (removal, owner's decision of 2026-12-29)
- **Scope:** three parts of customer routing that no screen can set: working hours, the off-hours policy, and escalation of unread conversations
- **Depends on:** nothing. #890 (675) and prompt 676 are open; 676 also changes the wire golden files, so expect a merge there.
- **Declared paths:** `contracts/Nx.Contracts.Omnichannel/Routing/`, the wire golden files, `server/Nx.Domain/Omnichannel/`, `server/Nx.Abstractions/Omnichannel/`, `server/Nx.Abstractions/Persistence/Omnichannel/`, `server/Nx.Application/Omnichannel/`, `server/Nx.Handlers/`, `server/Nx.Host/Omnichannel/OmnichannelRoutingWorker.cs`, `server/Nx.Infrastructure/Persistence/Omnichannel/`, `socket/Nx.Socket/Omnichannel/`, `wasm/Nx.Web.ViewModels/Screens/RoutingScreen.cs` (comment only), the tests of all of these, `tests/server/Nx.Server.TestDoubles/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`

## Findings

- The portal's routing form does not show these settings; it sends back what it read. The defaults are off (`use_working_hours` false, `escalate_unread_after_minutes` 0). So in practice the feature never runs, but every sweep asks the database for candidates (`ListEscalationCandidates`).
- Settings: `UseWorkingHours`, `UtcOffsetMinutes`, `WorkingDays`, `OffHoursPolicy`, `EscalateUnreadAfterMinutes`, `EscalationMaxExtraAgents` in `RoutingSettings`, `RoutingSettingsWire`, the socket snapshot, the rules, the mappers and the store. Types: `OffHoursPolicy`, `WorkingDay`, `WorkingDayWire`, `WorkingDaySnapshot`, `WorkingHoursCalculator`, `EscalationCandidate`.
- Behaviour: `RoutingEngine.EscalateAsync`, `IRoutingService.EscalateAsync`, `IAutoAssignStore.TryEscalateAsync` and the `escalate` branch of `AssignAsync`, `IRoutingQueueStore.ListEscalationCandidatesAsync`, `RoutingSql.AddEscalationAssignee`, `ConversationRecord.EscalationCount`, the writes of `escalation_count` in `RoutingSql` and `MessageAppendSql`, log event 2205, the off-hours branch of `RoutingEligibility.TryResolveOnlineOnly` and of `IsStalled`.

## Decided

1. All of it goes, with its tests. No setting, type, enum value, query, log event or comment of it stays.
2. **What stays and may not change:** automatic distribution (round robin, load balanced, self claim), the online policy, the cap per agent, keeping a returning customer's agent, shuffling, the agent pool, agent availability, conversation visibility, a conversation with several assignees made by hand, the queue drain by the sweep, the expiry of friend requests in the same worker. `UtcOffsetMinutes` of the care report is another thing: leave it.
3. Once off-hours is gone, routing no longer has a "not now" answer by the clock. Simplify what only existed for it (`TryResolveOnlineOnly`, the fresh clock reading per conversation, a `TimeProvider` nobody needs any more), but do not change when a queued conversation is retried.
4. **No migration in this PR.** The previous release still reads these columns while a deploy migrates (skill `postgres-and-tenancy`, migration rule 7). The columns have defaults, so inserts without them work. The PR body names the columns a later migration drops: in `omni_routing_settings` `escalate_unread_after_minutes`, `escalation_max_extra_agents`, `use_working_hours`, `utc_offset_minutes`, `working_days`, `off_hours_policy`; in `omni_conversation` `escalation_count`, `last_escalated_at`.
5. The orders of the remaining wire members close up; the golden files and the wire version follow the `wire-and-handlers` skill. No compatibility with older clients.
6. `RoutingSweepCharacterizationTests` and `RoutingSweepSnapshotTests` guard the behaviour that stays: take out only the cases about hours and escalation, and say in the PR which cases went and why. A case that mixes both keeps its other half.

## Definition of done

- `git grep -i -E "workinghours|working_hours|workingday|working_days|offhours|off_hours|escalate_unread|escalation_|escalateasync|escalationc"` finds only old migrations, the schema snapshot and `docs/`. "Escalation" of roles (RBAC) is untouched.
- A test that the sweep of an organization still drains the queue and still expires friend requests.
- An integration test that settings saved without the dropped columns are read back whole and that a row that was written with them still loads.
- The entries of these members are gone from `DeadMemberAllowList`.

## Verification

`Nx.Contracts.Tests`, `Nx.Socket.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Web.Tests`, `Nx.Architecture.Tests`; integration tests on a local PostgreSQL if Docker is missing, and say so.
