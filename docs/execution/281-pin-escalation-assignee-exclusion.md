# 281 — Pin the engine's own current-assignee exclusion in the escalation tests

> **Type:** test
> **Scope:** `server/omnichannel` routing (`tests/server/Nx.Application.Tests`)
> **Depends on:** none (prompt 277 / PR #368 is already on `origin/master`)
> **Declared paths:**
> - `tests/server/Nx.Application.Tests/RoutingSweepSnapshotTests.cs`
> - `server/Nx.Application/Omnichannel/Routing/RoutingEngine.cs` (mutation check only: edited temporarily in the working tree to prove the tests fail, then reverted; it MUST NOT appear in the final diff)

## Context

Prompt 277 made `RoutingEngine.EscalateAsync` read the current assignees from the `EscalationCandidate` instead of re-reading the conversation, and added `Escalate_AssigneeAlreadyOnCandidate_IsNeverChosenAgain` to prove an assignee is never picked again. That test passes even when the engine's own exclusion is deleted, because the in-memory store applies the same exclusion again. A test that cannot fail is not protection: the exclusion exists so the engine does not load-check, cap-check or presence-check agents that can never be chosen, and so the store is not handed a candidate list that includes assignees. This prompt is test-only: it makes the test observe the engine's output (the candidate list handed to the store) rather than the store's final result. No schema, wire, contract or production change.

## Findings

- Verified: the engine's own exclusion is `HashSet<Guid> current = [.. candidate.AssigneeMemberIds];` followed by `account.Available.FindAll(id => !current.Contains(id))` passed to `ApplyLoadAndPresenceAsync`. — `server/Nx.Application/Omnichannel/Routing/RoutingEngine.cs:143-146`
- Verified: if `eligible.Count == 0` the engine `continue`s and never calls the store. — `server/Nx.Application/Omnichannel/Routing/RoutingEngine.cs:147-150`
- Verified: otherwise the engine passes `eligible` as `Candidates` to `IAutoAssignStore.TryEscalateAsync`. — `server/Nx.Application/Omnichannel/Routing/RoutingEngine.cs:152-158`
- Verified: the port contract itself says "Candidates already assigned are skipped", so the store excludes assignees independently. — `server/Nx.Abstractions/Persistence/Omnichannel/IAutoAssignStore.cs:31`
- Verified: the in-memory store does exactly that: `request.Candidates.Where(c => !conversation.AssigneeMemberIds.Contains(c)).Distinct()`. — `tests/server/Nx.Server.TestDoubles/InMemoryRoutingStore.cs:279`
- Verified (why the test is vacuous): `Env` hands `this.Routing` (an `InMemoryRoutingStore`) to the engine as both `IAutoAssignStore` and `IRoutingQueueStore`, so the engine's output goes straight into `Assign` at `InMemoryRoutingStore.cs:279`. In `Escalate_AssigneeAlreadyOnCandidate_IsNeverChosenAgain` there are 2 agents, agent 0 is assigned, and the only assertion is the final assignee list `[Agents[0], Agents[1]]`. With the engine exclusion deleted, the store receives `[a0, a1]`, drops `a0` at line 279, picks `a1`, and the assertion still holds. — `tests/server/Nx.Application.Tests/RoutingSweepSnapshotTests.cs:175-187`, `:256`, `:320-326`
- Verified: `Env.SeedConversation` can seed at most ONE assignee (`assignee is { } a ? [a.Value] : []`), so there is no multi-assignee case today. — `tests/server/Nx.Application.Tests/RoutingSweepSnapshotTests.cs:348-371`
- Verified: `AutoAssignRequest.Candidates` carries the engine's list; the record is in `Nx.Domain.Omnichannel.Routing`, already imported by the test file. — `server/Nx.Domain/Omnichannel/Routing/RoutingRecords.cs:92`
- Verified: the sibling `Escalation_AddsAnExtraAgent_AndKeepsTheOriginalAssignee` has the same property (2 agents, store filters); it is a behaviour test and is left untouched. — `tests/server/Nx.Application.Tests/RoutingServiceTests.cs:517-538`
- Suspected: none. Confirm the claim by the mutation check in the Definition of done; do not trust this analysis alone.

## Tasks

1. In `tests/server/Nx.Application.Tests/RoutingSweepSnapshotTests.cs` add a private nested sealed class `RecordingAutoAssign : IAutoAssignStore` (next to the existing `Counting*` helpers) that wraps the `InMemoryRoutingStore`, delegates `TryAutoAssignAsync` and `TryEscalateAsync` unchanged, and records every `TryEscalateAsync` call as `(Guid ConversationId, Guid[] Candidates)` in a public `List<(Guid ConversationId, Guid[] Candidates)> EscalateCalls`. Copy `request.Candidates` into an array at call time (`[.. request.Candidates]`) so later mutation of the list cannot change the record.
2. In `Env`: add `public RecordingAutoAssign AutoAssign { get; }`, construct it as `new RecordingAutoAssign(this.Routing)` in the constructor and pass it as the 4th engine argument (`autoAssign`) instead of `this.Routing` (`:256`). Keep `this.Routing` as the 5th argument (`queue`). `AgentAvailabilityService` and all other wiring stay unchanged.
3. Extend `Env.SeedConversation` (`:348`) with an optional `IReadOnlyList<Guid>? assignees = null` parameter placed AFTER the existing optional ones (all 8 existing call sites use positional `previous` plus named `assignee:` / `waitingSince:`, so none breaks). When `assignees` is not null it wins over `assignee`; otherwise behaviour is unchanged.
4. Rewrite `Escalate_AssigneeAlreadyOnCandidate_IsNeverChosenAgain` (keep the name) with 3 agents (`Env.CreateAsync(3, ...)`, same settings as today), assignee `Agents[0]`, waiting 30 minutes. After `EscalateAsync` returns `1`, assert BOTH:
   - the stored assignees are `[Agents[0], Agents[1]]` or `[Agents[0], Agents[2]]` (exactly 2 entries, first is `Agents[0]`, no duplicate), and
   - `Assert.Single(env.AutoAssign.EscalateCalls)` has `ConversationId == conversation` and `Candidates` equal (order-insensitive: compare after `OrderBy`) to `[Agents[1], Agents[2]]`; in particular `Assert.DoesNotContain(env.Agents[0].Value, call.Candidates)`.
5. Add these sibling facts in the same class, each with its own `Env` (all with `EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1` unless stated):
   - `Escalate_TwoAssigneesOnCandidate_BothExcludedFromCandidates`: 3 agents, `assignees: [Agents[0], Agents[1]]`; expect `1` escalated, the single recorded `Candidates` equal `[Agents[2]]`, stored assignees `[Agents[0], Agents[1], Agents[2]]`.
   - `Escalate_OnlyEligibleAgentIsTheAssignee_NeverCallsTheStore`: 1 agent, assigned; expect `EscalateAsync` returns `0`, `env.AutoAssign.EscalateCalls` is empty, stored assignees unchanged `[Agents[0]]`. (With the exclusion removed the engine would call the store with `[a0]`; this case pins the early `continue` at `RoutingEngine.cs:147-150`.)
   - `Escalate_AssigneeIsExcludedBeforeTheLoadCapIsRead`: 3 agents, `MaxUnrepliedPerAgent = 2` added to the settings, assignee `Agents[0]`; after `EscalateAsync` assert `env.Availability.GetLoadsCalls == 1` and the recorded candidates equal `[Agents[1], Agents[2]]`. (The cap read must not include an agent that can never be picked; `GetLoadsAsync` receives `eligible`, not `Available`.) If the `GetLoadsAsync` argument is needed to make the case falsifiable, extend `CountingAvailability` to record the last `memberIds` array in a public `LastLoadMemberIds` property and assert it equals `[Agents[1], Agents[2]]` order-insensitively; otherwise omit this extension.
6. Run the mutation check (see Definition of done) and revert it. Do not touch any other file.

## Constraints

- Test-only. Stay within `RoutingSweepSnapshotTests.cs`; the temporary `RoutingEngine.cs` edit is reverted before commit (`do-not-do`, `review-gates`).
- Do NOT change `InMemoryRoutingStore.Assign` (`:279`) to stop excluding assignees. That exclusion mirrors the real store contract (`IAutoAssignStore.cs:31`) and other tests rely on it; the fix is to observe the engine's output, not to weaken the fake. This is the plausible wrong fix.
- Do NOT assert on the fake's final result alone for the exclusion; the final assignee list is necessary but never sufficient here.
- Do NOT delete, skip or loosen any existing assertion. Do NOT add a test that pins a source line count or file size (owner decision) (`testing`, `do-not-do`).
- Style (`csharp-aot`): 2-line PPN Systems Apache-2.0 header already present, explicit types (no `var`), `this.` on instance members, no `Nx`/`Nalix`/`Avalonia` type prefixes, `ConfigureAwait(true)` in tests as in the surrounding file, and never write `Org` for Organization.
- No schema, wire, contract or `WireProtocol.Version` change; no new packet; no golden-manifest change. No Docker is available to you: this suite uses only in-memory fakes, so it runs locally.
- Avoid every path owned by in-flight prompts 278 (storage/retention), 279 (`app/Nx.Shell/Services`) and 280 (push/FCM).
- If the tree has moved and `RoutingEngine.cs:143-146` no longer matches the Findings, merge the latest master with `git merge origin/master`, re-locate the exclusion and adapt; if it was removed entirely, stop and open a `blocked` issue instead of editing production code.

## Definition of done

- [ ] `RoutingSweepSnapshotTests.Escalate_AssigneeAlreadyOnCandidate_IsNeverChosenAgain` asserts that the single `TryEscalateAsync` call recorded by `Env.AutoAssign` carries exactly `[Agents[1], Agents[2]]` as `Candidates` and that `Agents[0]` is absent.
- [ ] New facts `Escalate_TwoAssigneesOnCandidate_BothExcludedFromCandidates`, `Escalate_OnlyEligibleAgentIsTheAssignee_NeverCallsTheStore` and `Escalate_AssigneeIsExcludedBeforeTheLoadCapIsRead` exist and pass on unmodified production code.
- [ ] Mutation check (performed locally, then reverted): temporarily replace `account.Available.FindAll(id => !current.Contains(id))` at `RoutingEngine.cs:145` with `account.Available`; build and run the test class; `Escalate_AssigneeAlreadyOnCandidate_IsNeverChosenAgain`, `Escalate_TwoAssigneesOnCandidate_BothExcludedFromCandidates` and `Escalate_OnlyEligibleAgentIsTheAssignee_NeverCallsTheStore` FAIL (the last one because the store is now called once). Before the change, the old version of the first test is confirmed to PASS under the same mutation (proves the vacuity). Record both outcomes in the PR description.
- [ ] After reverting the mutation, `git diff origin/master --name-only` lists exactly one file: `tests/server/Nx.Application.Tests/RoutingSweepSnapshotTests.cs`.
- [ ] All other tests in `RoutingSweepSnapshotTests` (counts such as `Escalate_TenCandidatesOnOneAccount_ReadsAccountDataOnce`) still pass unchanged, i.e. the new wrapper does not alter the engine's round-trip counts.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --filter "FullyQualifiedName~RoutingSweepSnapshotTests" --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --filter "FullyQualifiedName~RoutingServiceTests|FullyQualifiedName~RoutingSweepCharacterizationTests" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(Tests that need Testcontainers, such as `RoutingStoreIntegrationTests`, are skipped locally and run in CI.)

## Out of scope

- Any production change, including to `RoutingEngine`, `IAutoAssignStore`, SQL, or `InMemoryRoutingStore` / `Nx.Server.TestDoubles`.
- Making the in-memory store stricter or looser, adding a Postgres-backed variant of these cases, or touching `RoutingStoreIntegrationTests`.
- Rewriting `Escalation_AddsAnExtraAgent_AndKeepsTheOriginalAssignee` or other behaviour tests in `RoutingServiceTests.cs`.
- Any line-count or file-size pin, new architecture test, schema, wire contract or migration.
