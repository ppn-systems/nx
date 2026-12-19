# 214 — Move the automatic-routing eligibility rules from RoutingEngine into a pure Domain policy and lock the boundary

> **Coordinator decisions (binding):**
> - Dev phase: this prompt makes no wire, contract, migration or SQL change; `WireProtocol.Version` stays 1; golden manifests are untouched.
> - Prompt 212 (Infrastructure perf) is running: do not touch `server/Nx.Infrastructure/**`. This prompt needs no Infrastructure file.
> - Do not touch any path in the in-flight list.
> - Owner decision: no line-count pin, cap or budget in any test (prompt 215 removes the existing ones). Lock the boundary with structural tests only; do not add a line-count assertion and do not size the refactor to fit one.
> - The executor has no Docker: Testcontainers-based integration tests are left to CI; state in the PR body that they were not run. Never skip or weaken a test, never write "Org", never prefix a C# type with `Nx`.

> **Type:** refactor
> **Scope:** `server/omnichannel routing` (Domain policy extracted from the Application engine) + architecture test
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Domain/Omnichannel/Routing/RoutingEligibility.cs` (new)
> - `server/Nx.Application/Omnichannel/Routing/RoutingEngine.cs`
> - `tests/server/Nx.Application.Tests/RoutingEligibilityTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/RoutingDomainBoundaryTests.cs` (new)

## Context

`RoutingEngine` (`server/Nx.Application/Omnichannel/Routing/RoutingEngine.cs`, 449 lines) mixes orchestration (store reads, `IAutoAssignStore` calls, logging, event publishing) with pure business rules deciding who is eligible for an automatic assignment: pool ordering, availability and member-status filtering, sticky (returning-customer) agent selection, the per-agent unreplied cap, the online/prefer-online presence filter, the off-hours policy, and the "every queued conversation fails identically" shortcut. These rules need no I/O and belong in `Nx.Domain` next to `WorkingHoursCalculator` and `WeightedCycle`; the domain is anemic here (`RoutingRecords.cs` holds only data). This prompt moves exactly those rules, behaviour-identical, into one static Domain policy with unit tests, makes `RoutingEngine` call it, and adds a structural architecture test that fails if the rules drift back into Application or the Domain gains an outward dependency. Store round-trip counts must not change.

## Findings

All facts verified on `master` 326e6d2.

- Verified: the pure rules live in `RoutingEngine`: `TryResolveOnlineOnly` (`RoutingEngine.cs:272-286`, uses `WorkingHoursCalculator.IsWithin`, `OffHoursPolicy`, `OnlinePolicy`), pool ordering by `SortOrder` then `MemberId` (`:317-321`), availability/sticky classification (`:326-366`: lookup a member when `status == Available || (keep && status != Locked)`; `Available` list needs `MemberStatus.Active` and `status == Available`; sticky-eligible needs `keep && status != Locked`; a member without a status row counts as `Available`, `:363-364`), previous-assignee sticky pick (`:224-228`), the unreplied cap filter (`:376-396`, a member with no load row is under the cap), the presence filter (`:398-415`: `onlineOnly || PreferOnline` keeps online agents, falls back to all under-cap agents only when not `onlineOnly` and nobody is online), and `CannotRouteNow` (`:256-270`).
- Verified: engine I/O stays: `_settings.GetSettingsAsync/GetAgentsAsync` (`:301-305`), `_availability.ListAvailabilityAsync/GetLoadsAsync` (`:191`, `:381`), `_members.GetMemberStatusesAsync` (`:343-345`), `_presence.IsOnline` (`:294`, `:405`), `_autoAssign.TryAutoAssignAsync/TryEscalateAsync` (`:233`, `:158`).
- Verified: sibling pure types already live in the target namespace: `WorkingHoursCalculator` (`server/Nx.Domain/Omnichannel/Routing/WorkingHoursCalculator.cs:9`), `WeightedCycle`, and records `RoutingSettings`, `RoutingAgent`, `AgentStatus`, `AgentLoad` (`RoutingRecords.cs`). `Nx.Domain.csproj` references only `Nalix.Abstractions` and `contracts/Nx.Contracts.*`, so `AgentAvailability`, `OnlinePolicy`, `OffHoursPolicy`, `RoutingMode` (`Nx.Contracts.Omnichannel`) and `MemberStatus` (`Nx.Contracts.Identity`) are usable from Domain.
- Verified: behaviour is already characterised by `tests/server/Nx.Application.Tests/RoutingSweepSnapshotTests.cs` (exact round-trip counts through `RoutingEngine`, e.g. `Drain_CapTwo_ThreeAgents_TwentyQueued_ReadsLoadsPerConversation`, `:60`) built on `RoutingServiceComposer` and `tests/server/Nx.Server.TestDoubles/InMemoryRoutingStore.cs`; `RoutingDomainTests.cs` covers `WorkingHoursCalculator`/`WeightedCycle`. They must stay green and unmodified (not in Declared paths); they are the proof of "no behaviour change".
- Verified: `LayerDependencyTests.cs:36-41` already pins `Nx.Domain` to zero server project references; the new test adds assembly-level and rule-location checks.
- Suspected (confirm while editing, do not act): the `id => !current.Contains(id)` filter in `EscalateAsync` (`:124-177`) is orchestration over current assignees; leave it in the engine.

## Tasks

1. Create `server/Nx.Domain/Omnichannel/Routing/RoutingEligibility.cs`: `public static class RoutingEligibility` in namespace `Nx.Domain.Omnichannel.Routing`, 2-line PPN Systems header, XML docs on every public member, explicit types, no `var`. All members pure (no I/O, no `Task`, no `ILogger`, no `TimeProvider`; time is a parameter):
   - `bool TryResolveOnlineOnly(RoutingSettings settings, DateTimeOffset now, out bool onlineOnly)` — body of `RoutingEngine.TryResolveOnlineOnly` verbatim.
   - `List<RoutingAgent> OrderPool(IReadOnlyList<RoutingAgent> pool)` — copy then sort by `SortOrder`, then `MemberId`.
   - `bool NeedsMemberStatusLookup(AgentAvailability status, bool keepReturningCustomerAgent)` => `status == Available || (keep && status != Locked)`.
   - `bool IsStickyEligible(AgentAvailability status, bool keepReturningCustomerAgent)` => `keep && status != Locked`.
   - `Guid? PickSticky(IReadOnlyList<Guid> previousAssigneeMemberIds, IReadOnlySet<Guid> stickyEligible)` — first previous assignee that is sticky-eligible, in order (`HashSet<Guid>` implements `IReadOnlySet<Guid>`).
   - `List<Guid> FilterUnderUnrepliedCap(List<Guid> available, IReadOnlyList<AgentLoad> loads, int maxUnrepliedPerAgent)` — returns `available` itself (same reference) when cap `<= 0`; otherwise keeps members with no load row or `Unreplied < cap`.
   - `List<Guid> ApplyPresence(List<Guid> underCap, Func<Guid, bool> isOnline, bool onlineOnly, OnlinePolicy policy)` — final block of `ApplyLoadAndPresenceAsync` (`:398-415`).
   - `bool AnyOnline(IReadOnlyList<Guid> ids, Func<Guid, bool> isOnline)`.
   - `bool IsStalled(RoutingSettings settings, DateTimeOffset now, bool eligibleLoaded, IReadOnlyList<Guid> available, int stickyEligibleCount, Func<Guid, bool> isOnline)` — body of `CannotRouteNow` with `stickyPossible = settings.KeepReturningCustomerAgent && stickyEligibleCount > 0`.
2. Edit `RoutingEngine.cs` so it delegates to `RoutingEligibility` and keeps only orchestration: delete the private `TryResolveOnlineOnly` and `AnyOnline`; replace the sort lambda, availability/sticky `if`s, sticky loop, cap loop, presence loops and `CannotRouteNow`'s boolean logic with policy calls. Build the presence delegate once per call (`Func<Guid, bool> isOnline = id => _presence.IsOnline(organizationId, new MemberId(id));`). Keep the early guard in `ApplyLoadAndPresenceAsync` returning `[]` before `GetLoadsAsync` when nobody is available or `onlineOnly` and nobody is online (it keeps `GetLoadsCalls` at 0 in `RoutingSweepSnapshotTests`). Do not change any store call, its arguments or order, or the log/event calls. Keep `RoutingPass`/`AccountRouting` in the file. No new `partial` file.
3. Create `tests/server/Nx.Application.Tests/RoutingEligibilityTests.cs` (`public sealed class RoutingEligibilityTests`, plain xUnit, no database). Methods (exact names, concrete asserted values):
   - `TryResolveOnlineOnly_WithinHours_FollowsOnlinePolicy` (`OnlineOnly` → true, `PreferOnline` → false).
   - `TryResolveOnlineOnly_OffHoursQueue_ReturnsFalse` (`UseWorkingHours`, Monday-only schedule, a Sunday instant, `OffHoursPolicy.Queue`).
   - `TryResolveOnlineOnly_OffHoursOnlineOnly_ForcesOnlineOnly` (returns true, `onlineOnly == true` even with account policy `PreferOnline`).
   - `OrderPool_SortsBySortOrderThenMemberId_AndDoesNotMutateInput`.
   - `NeedsMemberStatusLookup_Matrix` and `IsStickyEligible_Matrix` (`[Theory]` over every `AgentAvailability` member via `Enum.GetValues`, both values of `keep`).
   - `PickSticky_ReturnsFirstEligiblePreviousAssignee_InOrder`, `PickSticky_NoneEligible_ReturnsNull`.
   - `FilterUnderUnrepliedCap_ZeroCap_ReturnsSameInstance` (`Assert.Same`), `FilterUnderUnrepliedCap_DropsAgentsAtOrOverCap_KeepsAgentsWithoutLoadRow`.
   - `ApplyPresence_OnlineOnly_NobodyOnline_ReturnsEmpty`, `ApplyPresence_PreferOnline_NobodyOnline_FallsBackToUnderCap`, `ApplyPresence_PreferOnline_SomeOnline_ReturnsOnlineInOrder`, `ApplyPresence_OtherPolicy_ReturnsUnderCapUnchanged` (read `OnlinePolicy` in `contracts/Nx.Contracts.Omnichannel/Routing` first and use `OnlinePolicy.IgnoreOnline`).
   - `IsStalled_OffHoursQueue_True`, `IsStalled_EligibleNotLoaded_False`, `IsStalled_NoAvailableNoSticky_True`, `IsStalled_StickyPossible_False`, `IsStalled_OnlineOnlyNobodyOnline_True`.
4. Create `tests/architecture/Nx.Architecture.Tests/RoutingDomainBoundaryTests.cs` (`public sealed class RoutingDomainBoundaryTests`, reuse `RepositoryLayout`, style of `OmnichannelApplicationStructureTests.cs`). Structural only, no line counts:
   - `RoutingEligibility_IsPureStaticDomainPolicy`: type `Nx.Domain.Omnichannel.Routing.RoutingEligibility` from the `Nx.Domain` assembly is `IsAbstract && IsSealed`; no public method returns `Task`, `Task<>`, `ValueTask`, `ValueTask<>` or takes a `CancellationToken`.
   - `DomainAssembly_ReferencesNoOtherNxLayer`: `Nx.Domain` `GetReferencedAssemblies()` names starting with `Nx.` are all `Nx.Contracts.*`; none is `Nx.Abstractions`, `Nx.Application`, `Nx.Infrastructure`, `Nx.Handlers`, `Nx.Host`.
   - `RoutingEngine_DoesNotReimplementEligibilityRules`: `RoutingEngine.cs` text does NOT contain (ordinal) `WorkingHoursCalculator`, `OffHoursPolicy`, `AgentAvailability.Locked`, `OnlinePolicy.PreferOnline`, `.Sort(`, `SortOrder`, `Unreplied <`; and DOES contain `RoutingEligibility.`.
   - `RoutingEligibilityRules_LiveOnlyInDomain`: scan every `*.cs` under `server/Nx.Application` and assert none declares a method named `TryResolveOnlineOnly`, `OrderPool`, `PickSticky`, `FilterUnderUnrepliedCap`, `ApplyPresence`, `IsStalled`, `AnyOnline`.

## Constraints

- Skills: `csharp-aot`, `omnichannel`, `testing`, `do-not-do`, `review-gates`. Explicit types (no `var`), `this.` on instance members, 2-line header, XML docs on public members, no `Nx`/`Nalix`/`Avalonia` type prefixes, never "Org".
- Pure refactor: identical store call sequence, arguments and counts. `RoutingSweepSnapshotTests` and `RoutingDomainTests` pass unmodified; if one fails the extraction changed behaviour, fix the extraction, never the test.
- Plausible wrong fix: moving `IAgentPresence`, `IAgentAvailabilityStore` or any Abstractions type into Domain, or giving the policy an `Nx.Abstractions` reference. Domain stays dependency-free; presence arrives as `Func<Guid, bool>`, loads/availability as existing Domain records.
- No "optimisation" in the same change (no batching/caching changes); `RoutingSweepSnapshotTests` counts are the contract. SQL perf is prompt 212's.
- Do not touch `RoutingSettingsService`, `AgentAvailabilityService`, `RoutingService`, `IRoutingEngine` or any Abstractions interface.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `RoutingEligibility.cs` exists as a static class with exactly the nine members in Task 1; `git grep -n "TryResolveOnlineOnly" -- server` matches only `RoutingEligibility.cs` and its call sites.
- [ ] `RoutingEngine.cs` contains none of the substrings forbidden in Task 4 and every store/log/event call from `master` is still present in the same order.
- [ ] All `RoutingEligibilityTests` methods in Task 3 pass.
- [ ] `RoutingSweepSnapshotTests` and `RoutingDomainTests` pass unchanged.
- [ ] The four `RoutingDomainBoundaryTests` methods pass; the PR body states that re-pasting `WorkingHoursCalculator` into `RoutingEngine.cs` makes `RoutingEngine_DoesNotReimplementEligibilityRules` fail (verified once locally, then reverted).
- [ ] No test or source file in the diff contains a new line-count assertion.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`; PR body says Testcontainers tests were not run locally.

## Verification

```pwsh
# Run sequentially, never in parallel, never against Nx.sln:
dotnet build server/Nx.Domain/Nx.Domain.csproj -c Release
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~RoutingEligibilityTests|FullyQualifiedName~RoutingSweepSnapshotTests|FullyQualifiedName~RoutingDomainTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any Infrastructure file (`PostgresAutoAssignStore`, routing SQL): prompt 212 owns Infrastructure perf.
- Changing routing behaviour, read batching/caching, wire contracts, migrations, `IRoutingEngine`.
- Chat edit/recall window, friend-request transitions, role-priority rules (already in `ChatDomainPolicy`/`RoleAuthorizationPolicy` or SQL owned by Infrastructure).
- New value objects, packets, other Application service splits, any line-count test.
