# 252 — Move routing-settings validation into a pure Domain policy

> **Type:** refactor
> **Scope:** `server/omnichannel-routing`
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Domain/Omnichannel/Routing/RoutingSettingsRules.cs`
> - `server/Nx.Application/Omnichannel/Routing/RoutingSettingsService.cs`
> - `tests/server/Nx.Application.Tests/RoutingSettingsRulesTests.cs`
> - `tests/server/Nx.Application.Tests/C2SBoundsDomainTieTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/RoutingSettingsRulesBoundaryTests.cs`

## Context

Automatic-routing eligibility already lives in the pure Domain policy `RoutingEligibility`, and `RoutingDomainBoundaryTests` stops it from being re-inlined into `RoutingEngine`. The routing-settings admin rules (allowed ranges for mode, presence policy, escalation, UTC offset, working-day windows, pool size and agent weight) were not moved: they sit in `RoutingSettingsService` as private constants plus a private `Validate` method, so the rule is only reachable through the async service with fakes, and the wire-bound tie test has to read private constants by reflection. This prompt extracts them, behaviour-preserving, into a static pure `RoutingSettingsRules` in `Nx.Domain`, covers it with a decision-table test, and adds a structural test that fails if the rule is inlined back into the service. Every query stays scoped by `organization_id`; this prompt touches no SQL.

## Findings

- Verified: the limits are private constants of the service (`MaxAgents = 200`, `MaxWorkingDays = 28`, `MaxWeight = 100`, `MaxEscalationMinutes = 7*24*60`, `MaxEscalationAgents = 10`) — `server/Nx.Application/Omnichannel/Routing/RoutingSettingsService.cs:20-30`.
- Verified: `SetSettingsAsync` order is gate (`:86`), `Validate(command)` (`:92-96`, returns `OpStatus.Invalid`), then `ValidateTargetMembersAsync` (`:104-110`, `Forbidden` mapped to `Invalid`, others passed through), then `SaveSettingsAsync` (`:112`) and publish (`:120`).
- Verified: the private `Validate` (`RoutingSettingsService.cs:146-184`) is pure: it rejects `ChannelAccountId == Guid.Empty`; any of `Mode`, `OnlinePolicy`, `Visibility`, `OffHoursPolicy` not `Enum.IsDefined`; `MaxUnrepliedPerAgent` outside `0..10_000`; `EscalateUnreadAfterMinutes` outside `0..MaxEscalationMinutes`; `EscalationMaxExtraAgents` outside `0..MaxEscalationAgents`; `UtcOffsetMinutes` outside `-720..840`; `WorkingDays.Count > MaxWorkingDays`; `Agents.Count > MaxAgents`; per working day `DayOfWeek > 6` or `StartMinute`/`EndMinute` outside `0..1440`; per agent `MemberId == Guid.Empty`, `Weight` outside `1..MaxWeight`, or a duplicate `MemberId`.
- Verified: `RoutingSettings`, `RoutingAgent` and `WorkingDay` are Domain records — `server/Nx.Domain/Omnichannel/Routing/RoutingRecords.cs:11,15,60`; the enums come from `Nx.Contracts.Omnichannel`, which `Nx.Domain` already references (`RoutingEligibility.cs:6`).
- Verified: `C2SBoundsDomainTieTests` reads the two private limits via reflection (`tests/server/Nx.Application.Tests/C2SBoundsDomainTieTests.cs:74-75`, helper `Private` at `:135-140`); `Private` is still used by other rows (`:104-105`), so it must stay.
- Verified: the only service-level validation test is `RoutingServiceTests.SetSettings_ValidatesAgentsWeightsAndHours` (`tests/server/Nx.Application.Tests/RoutingServiceTests.cs:73-97`); it does not cover mode/policy enums, the 10_000 cap, escalation limits, the `0`/`1440` window edges, or the exact boundary values. Leave it untouched as a service-level regression guard.
- Verified: the pattern to follow is `RoutingEligibility` (static, pure, `ArgumentNullException.ThrowIfNull`) and its guard `tests/architecture/Nx.Architecture.Tests/RoutingDomainBoundaryTests.cs:30-45` (static class, no async, no `CancellationToken`) and `:90-112` (rule methods must not be declared outside the Domain).
- Suspected: none. `contracts/Nx.Contracts.Omnichannel/Routing/RoutingSettingsWire.cs:17,20` doc comments name `RoutingSettingsService.MaxWorkingDays/MaxAgents`; they become stale but are outside this prompt (contracts have their own prompt), so do not edit them.

## Tasks

1. Create `server/Nx.Domain/Omnichannel/Routing/RoutingSettingsRules.cs` (2-line PPN Systems Apache-2.0 header, `namespace Nx.Domain.Omnichannel.Routing;`): `public static class RoutingSettingsRules` with `public const int` members `MaxAgents = 200`, `MaxWorkingDays = 28` (keep the existing summary text "a default the owner may change"), `MaxWeight = 100`, `MaxUnrepliedPerAgentLimit = 10_000`, `MaxEscalationMinutes = 7 * 24 * 60`, `MaxEscalationAgents = 10`, `MinUtcOffsetMinutes = -720`, `MaxUtcOffsetMinutes = 840`, `MaxMinuteOfDay = 1440`, `MaxDayOfWeek = 6`, and `public static bool IsValid(RoutingSettings settings, IReadOnlyList<RoutingAgent> agents)` containing exactly the rule listed in the third Findings bullet (same checks, same early-exit order is irrelevant because the result is a bool). `ArgumentNullException.ThrowIfNull` both arguments. No I/O, no `async`, no `CancellationToken`, XML docs on every public member, explicit types, no `var`.
2. Edit `server/Nx.Application/Omnichannel/Routing/RoutingSettingsService.cs`: delete the five private constants (`:20-30`) and the private `Validate` method (`:146-184`); replace `OpStatus validation = Validate(command); if (validation != OpStatus.Ok) { return validation; }` with `if (!RoutingSettingsRules.IsValid(command.Settings, command.Agents)) { return OpStatus.Invalid; }`. Keep the gate-then-validate-then-member-check order and every other line unchanged. Remove `using` directives that become unused (keep `System.Collections.Generic` only if still needed; the build must have 0 warnings).
3. Update `tests/server/Nx.Application.Tests/C2SBoundsDomainTieTests.cs:74-75`: use `RoutingSettingsRules.MaxAgents` and `RoutingSettingsRules.MaxWorkingDays` instead of `Private(typeof(RoutingSettingsService), ...)`; add `using Nx.Domain.Omnichannel.Routing;`. Do not touch other rows or the `Private` helper.
4. Create `tests/server/Nx.Application.Tests/RoutingSettingsRulesTests.cs` (xUnit, namespace `Nx.Application.Tests`): a valid baseline helper (`RoutingSettings.CreateDefault(Guid.CreateVersion7())` plus one `RoutingAgent` with weight 1) and a `[Theory]` decision table, one row per rule edge. Required method names and rows:
   - `IsValid_BaselineSettings_ReturnsTrue`; `IsValid_NoAgentsAndNoWorkingDays_ReturnsTrue`.
   - `IsValid_EmptyChannelAccountId_ReturnsFalse`.
   - `IsValid_UndefinedEnum_ReturnsFalse` with rows `(RoutingMode)42`, `(OnlinePolicy)42`, `(VisibilityMode)42`, `(OffHoursPolicy)42`.
   - `IsValid_MaxUnrepliedPerAgent_Boundaries`: `-1` false, `0` true, `10_000` true, `10_001` false.
   - `IsValid_EscalateUnreadAfterMinutes_Boundaries`: `-1` false, `0` true, `MaxEscalationMinutes` true, `MaxEscalationMinutes + 1` false.
   - `IsValid_EscalationMaxExtraAgents_Boundaries`: `-1` false, `0` true, `10` true, `11` false.
   - `IsValid_UtcOffsetMinutes_Boundaries`: `-721` false, `-720` true, `840` true, `841` false.
   - `IsValid_WorkingDayWindow_Boundaries`: day `7` false, day `6` true; start/end `-1` false, `0` true, `1440` true, `1441` false; `WorkingDays.Count` `28` true, `29` false.
   - `IsValid_AgentWeight_Boundaries`: `0` false, `1` true, `100` true, `101` false.
   - `IsValid_AgentPool_Boundaries`: empty `MemberId` false; duplicate `MemberId` false; `200` distinct agents true; `201` false.
   - `IsValid_NullArguments_Throw` for both parameters.
   Keep the existing `RoutingServiceTests` untouched; they still pass through the service.
5. Create `tests/architecture/Nx.Architecture.Tests/RoutingSettingsRulesBoundaryTests.cs` (namespace `Nx.Architecture.Tests`, use `RepositoryLayout.Root`, `RepositoryLayout.Assemblies`, `RepositoryLayout.Relative` exactly as `RoutingDomainBoundaryTests` does; do not edit `RepositoryLayout.cs`). Structural tests only, no line counts:
   - `RoutingSettingsRules_IsPureStaticDomainPolicy`: type `Nx.Domain.Omnichannel.Routing.RoutingSettingsRules` exists in assembly `Nx.Domain`, is static (abstract + sealed), no public static method returns `Task`/`ValueTask` or takes a `CancellationToken`, and `IsValid` exists.
   - `RoutingSettingsService_DoesNotReimplementSettingsRules`: the text of `server/Nx.Application/Omnichannel/Routing/RoutingSettingsService.cs` contains `RoutingSettingsRules.IsValid` and none of `Enum.IsDefined`, `MaxWeight`, `MaxAgents`, `MaxWorkingDays`, `MaxEscalation`, `10_000`, `UtcOffsetMinutes`, `StartMinute`, `static OpStatus Validate`.
   - `RoutingSettingsRules_AreDeclaredOnlyInDomain`: scan `server/Nx.Application` (skip `bin`/`obj`) and fail if any file declares a method named `Validate`/`IsValid` that takes `RoutingSettings` or `SetRoutingSettingsCommand`, or a `const int` named `MaxAgents`, `MaxWorkingDays`, `MaxWeight`, `MaxEscalationMinutes`, `MaxEscalationAgents` under a `Routing` folder; message names the file via `RepositoryLayout.Relative`.
   Prove each structural test can fail: while developing, temporarily re-add a private `Validate` to the service, confirm the two service tests go red, then remove it again (do not commit the temporary change).

## Constraints

- Behaviour-preserving: `SetSettings` returns the same `OpStatus` for every input as before (`Invalid` for each rule above, `Forbidden` before it, `NotFound` for foreign members after it). No wire, SQL, migration, contract or manifest change; `WireProtocol.Version` stays `1`.
- `Nx.Domain` must reference only `Nx.Contracts.*` (`RoutingDomainBoundaryTests.DomainAssembly_ReferencesNoOtherNxLayer`); `RoutingSettingsRules` must not use `System.Security.Cryptography`, reflection or LINQ-heavy code on the hot path (`csharp-aot`, `do-not-do`).
- No per-file line-count assertion of any kind; the design is enforced only by the structural tests in task 5 (owner decision, prompt 215).
- Do not add a new partial file to any existing class, do not create a new service or interface, and do not touch `RoutingEngine`, `RoutingEligibility` or other services (`omnichannel`, `testing`).
- Plausible wrong fix: leaving the limits in the service and only making them `public` so the tie test stops using reflection. That keeps the rule undecidable without async fakes and is exactly what the structural test forbids.
- Never weaken or skip an existing test; `RoutingServiceTests.SetSettings_ValidatesAgentsWeightsAndHours` must stay as is and pass. Docker is unavailable to the executor, so run only the non-Testcontainers classes named below.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `RoutingSettingsRules.IsValid` returns `false` for `MaxUnrepliedPerAgent = 10_001`, `UtcOffsetMinutes = 841` and `-721`, `WorkingDay.DayOfWeek = 7`, `EndMinute = 1441`, agent `Weight = 0` and `101`, a duplicate agent `MemberId`, `201` agents, `29` working days, and `(RoutingMode)42`; and `true` at each inclusive boundary (`0`, `10_000`, `-720`, `840`, `1440`, `Weight` `1` and `100`, `200` agents, `28` days), proven by `RoutingSettingsRulesTests`.
- [ ] `RoutingSettingsService.cs` no longer contains `Validate`, `Enum.IsDefined` or the five private `Max*` constants, and calls `RoutingSettingsRules.IsValid` exactly once; `RoutingServiceTests.SetSettings_ValidatesAgentsWeightsAndHours` and `RoutingServiceTests` as a whole still pass unchanged.
- [ ] `C2SBoundsDomainTieTests` ties `RoutingSettingsWire.MaxAgents` to `RoutingSettingsRules.MaxAgents` (200) and `RoutingSettingsWire.MaxWorkingDays` to `RoutingSettingsRules.MaxWorkingDays` (28) without reflection for those two rows.
- [ ] `RoutingSettingsRulesBoundaryTests.RoutingSettingsRules_IsPureStaticDomainPolicy`, `RoutingSettingsService_DoesNotReimplementSettingsRules` and `RoutingSettingsRules_AreDeclaredOnlyInDomain` pass, and went red when a private `Validate` was temporarily re-added to the service.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Domain/Nx.Domain.csproj -c Release
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~RoutingSettingsRulesTests|FullyQualifiedName~RoutingServiceTests|FullyQualifiedName~RoutingDomainTests|FullyQualifiedName~C2SBoundsDomainTieTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Stale doc comments in `contracts/Nx.Contracts.Omnichannel/Routing/RoutingSettingsWire.cs:17,20` (contracts prompt) and the portal copy of the limits in `wasm/Nx.Web.ViewModels/Screens/RoutingScreen.cs:41,44`.
- The same private-constant pattern in `ConversationWorkflowService.MaxAssignees`, `OutboundMessageService.MaxBodyLength`, `TagService` limits and the inline quick-reply attachment checks; each is a separate slice.
- Per-attachment `GetObjectAsync` round trips in `QuickReplyService.ValidateAsync` (`QuickReplyService.cs:240-261`) and `FirstOrDefault` catalog scans in `TagService` (`:166`, `:232`): perf work needing a batch store method, separate prompt.
- Any change to routing engine behaviour, SQL, migrations, wire packets or `WireProtocol.Version`.
